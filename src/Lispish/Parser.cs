using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Lispish;

public class ParseException(string message, int line, int column)
    : Exception($"{message} (line {line}, column {column})")
{
    public int Line { get; } = line;
    public int Column { get; } = column;
}

/// <summary>
/// Parses text into s-expressions.
/// Syntax (Clojure-style numbers):
/// <list type="bullet">
/// <item>integers <c>42</c>, <c>-7</c>, hex <c>0xFF</c>, radix <c>2r1010</c> (<c>long</c>, promoted to big integers when too large)</item>
/// <item>big integers <c>42N</c>; ratios <c>1/2</c> (reduced; <c>4/2</c> reads as <c>2</c>)</item>
/// <item>doubles <c>1.5</c>, <c>3.</c>, <c>1e3</c>, <c>1.5e-3</c>, <c>##NaN</c>, <c>##Inf</c>, <c>##-Inf</c></item>
/// <item>decimals <c>1.5M</c>, <c>42M</c>; floats <c>1.5f</c>; bytes <c>255b</c></item>
/// <item>characters <c>#\a</c>, <c>#\😀</c>, <c>#\space</c>, <c>#\x41</c>; strings <c>"a\n"</c></item>
/// <item><c>nil</c>, <c>true</c>, <c>false</c>; keywords <c>:a</c></item>
/// <item>symbols <c>foo</c>, <c>+</c> (case-sensitive), package-qualified <c>pkg:name</c> and <c>pkg::name</c></item>
/// <item>lists <c>(a b)</c></item>
/// <item>quoting <c>'x</c>, <c>`x</c>, <c>,x</c>, <c>,@x</c>, which read as <c>(quote x)</c>, <c>(quasiquote x)</c>,
/// <c>(unquote x)</c> and <c>(unquote-splicing x)</c></item>
/// <item><c>;</c> line comments and nestable <c>#| ... |#</c> block comments</item>
/// <item>string escapes <c>\\ \" \n \r \t</c>, <c>\uXXXX</c> (a UTF-16 unit) and <c>\u{X...}</c> (a code point)</item>
/// </list>
/// </summary>
/// <remarks>
/// Allocation-conscious: the parser works over spans and allocates only the AST itself, namely one node per
/// value, one array per non-empty list and one string per string literal or newly seen symbol name.
/// Symbols are interned, small integers are cached and the empty list is shared.
/// </remarks>
public static class Parser
{
    /// <summary>Parses exactly one expression; anything other than trailing whitespace/comments is an error.</summary>
    public static SExprBase Parse(string text)
    {
        var stack = RentStack();
        try
        {
            var reader = new Reader(text, stack);
            reader.SkipTrivia();
            if (reader.AtEnd) throw reader.Error("Expected an expression but found end of input");
            var result = reader.ReadExpr();
            reader.SkipTrivia();
            if (!reader.AtEnd) throw reader.Error("Unexpected input after expression");
            return result;
        }
        finally
        {
            ReturnStack(stack);
        }
    }

    /// <summary>Parses zero or more top-level expressions.</summary>
    public static IReadOnlyList<SExprBase> ParseAll(string text)
    {
        var stack = RentStack();
        try
        {
            var reader = new Reader(text, stack);
            var results = new List<SExprBase>();
            reader.SkipTrivia();
            while (!reader.AtEnd)
            {
                results.Add(reader.ReadExpr());
                reader.SkipTrivia();
            }
            return results;
        }
        finally
        {
            ReturnStack(stack);
        }
    }

    // A per-thread scratch stack of in-progress list children, so building a list needs no temporary collection.
    [ThreadStatic] private static List<SExprBase>? t_stack;

    private static List<SExprBase> RentStack()
    {
        var stack = t_stack ?? new List<SExprBase>();
        t_stack = null; // guards against re-entrancy; a nested parse just gets its own stack
        return stack;
    }

    private static void ReturnStack(List<SExprBase> stack)
    {
        stack.Clear();
        t_stack = stack;
    }

    private static readonly List EmptyList = new(ImmutableArray<SExprBase>.Empty);

    private const int SmallIntMin = -16, SmallIntMax = 255;
    private static readonly IntValue[] SmallInts = CreateSmallInts();

    private static IntValue[] CreateSmallInts()
    {
        var cache = new IntValue[SmallIntMax - SmallIntMin + 1];
        for (var i = 0; i < cache.Length; i++) cache[i] = new IntValue(i + SmallIntMin);
        return cache;
    }

    private static IntValue MakeInt(long value) =>
        value is >= SmallIntMin and <= SmallIntMax ? SmallInts[value - SmallIntMin] : new IntValue(value);

    private static readonly ByteValue[] Bytes = CreateBytes();

    private static ByteValue[] CreateBytes()
    {
        var cache = new ByteValue[256];
        for (var i = 0; i < cache.Length; i++) cache[i] = new ByteValue((byte)i);
        return cache;
    }

    private static readonly CharacterValue[] AsciiChars = CreateAsciiChars();

    private static CharacterValue[] CreateAsciiChars()
    {
        var cache = new CharacterValue[128];
        for (var i = 0; i < cache.Length; i++) cache[i] = new CharacterValue(new Rune(i));
        return cache;
    }

    private static CharacterValue MakeChar(Rune r) => r.Value < AsciiChars.Length ? AsciiChars[r.Value] : new CharacterValue(r);

    // Symbols are interned for the life of the process, like in most Lisps. Lookup by span avoids allocating
    // a string for names that have been seen before.
    private static readonly ConcurrentDictionary<string, Symbol> Symbols = new();
    private static readonly ConcurrentDictionary<string, Symbol>.AlternateLookup<ReadOnlySpan<char>> SymbolLookup =
        Symbols.GetAlternateLookup<ReadOnlySpan<char>>();

    private static Symbol InternSymbol(ReadOnlySpan<char> token)
    {
        if (SymbolLookup.TryGetValue(token, out var existing)) return existing;
        return Symbols.GetOrAdd(token.ToString(), static t => MakeSymbol(t));
    }

    // Splits "pkg:name" / "pkg::name". Returns false for malformed qualified names (empty parts, extra colons).
    private static bool TrySplitQualified(ReadOnlySpan<char> token, out int packageLength, out int nameStart)
    {
        packageLength = nameStart = 0;
        var colon = token.IndexOf(':');
        if (colon <= 0) return false;

        packageLength = colon;
        nameStart = colon + (colon + 1 < token.Length && token[colon + 1] == ':' ? 2 : 1);
        var name = token[nameStart..];
        return !name.IsEmpty && !name.Contains(':');
    }

    private static Symbol MakeSymbol(string text)
    {
        if (!text.Contains(':')) return new Symbol(text);
        TrySplitQualified(text, out var packageLength, out var nameStart);
        return new Symbol(text[nameStart..], text[..packageLength], nameStart - packageLength == 2);
    }

    // Keywords are interned by name (without the colon), like symbols.
    private static readonly ConcurrentDictionary<string, KeywordValue> Keywords = new();
    private static readonly ConcurrentDictionary<string, KeywordValue>.AlternateLookup<ReadOnlySpan<char>> KeywordLookup =
        Keywords.GetAlternateLookup<ReadOnlySpan<char>>();

    private static KeywordValue InternKeyword(ReadOnlySpan<char> name)
    {
        if (KeywordLookup.TryGetValue(name, out var existing)) return existing;
        return Keywords.GetOrAdd(name.ToString(), static n => new KeywordValue(n));
    }

    private static readonly Symbol QuoteSymbol = InternSymbol("quote");
    private static readonly Symbol QuasiquoteSymbol = InternSymbol("quasiquote");
    private static readonly Symbol UnquoteSymbol = InternSymbol("unquote");
    private static readonly Symbol UnquoteSplicingSymbol = InternSymbol("unquote-splicing");

    // Reads one hex-escape: \uXXXX (exactly four digits, any UTF-16 unit) or \u{X...} (1-6 digits, a code point).
    // `index` is the position of the backslash. Returns false if the escape is malformed.
    private static bool TryReadUnicodeEscape(ReadOnlySpan<char> text, int index, out int codePoint, out int consumed)
    {
        codePoint = consumed = 0;
        var start = index + 2; // after "\u"
        if (start < text.Length && text[start] == '{')
        {
            var close = text[start..].IndexOf('}');
            if (close < 0) return false;
            var digits = text[(start + 1)..(start + close)];
            if (digits.Length is < 1 or > 6
                || !int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out codePoint)
                || !Rune.IsValid(codePoint))
                return false;
            consumed = close + 3; // \u{ ... }
            return true;
        }

        if (start + 4 > text.Length
            || !int.TryParse(text.Slice(start, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out codePoint))
            return false;
        consumed = 6;
        return true;
    }

    private ref struct Reader(string text, List<SExprBase> stack)
    {
        private readonly ReadOnlySpan<char> _text = text;
        private readonly List<SExprBase> _stack = stack;
        private int _pos;
        private int _line = 1;
        private int _column = 1;

        public readonly bool AtEnd => _pos >= _text.Length;

        public readonly ParseException Error(string message) => new(message, _line, _column);

        // Advances to an absolute index, keeping line/column in step.
        private void SkipTo(int index)
        {
            for (; _pos < index; _pos++)
            {
                if (_text[_pos] == '\n') { _line++; _column = 1; }
                else _column++;
            }
        }

        public void SkipTrivia()
        {
            while (!AtEnd)
            {
                var c = _text[_pos];
                if (char.IsWhiteSpace(c)) SkipTo(_pos + 1);
                else if (c == ';')
                {
                    var end = _text[_pos..].IndexOf('\n');
                    SkipTo(end < 0 ? _text.Length : _pos + end);
                }
                else if (c == '#' && _pos + 1 < _text.Length && _text[_pos + 1] == '|') SkipBlockComment();
                else break;
            }
        }

        // #| ... |# comments nest, as in Common Lisp.
        private void SkipBlockComment()
        {
            var (line, column) = (_line, _column);
            var depth = 1;
            var i = _pos + 2;
            while (depth > 0)
            {
                if (i + 1 >= _text.Length) throw new ParseException("Unterminated block comment", line, column);
                if (_text[i] == '|' && _text[i + 1] == '#') { depth--; i += 2; }
                else if (_text[i] == '#' && _text[i + 1] == '|') { depth++; i += 2; }
                else i++;
            }
            SkipTo(i);
        }

        // 'x  `x  ,x  ,@x  become (quote x), (quasiquote x), (unquote x), (unquote-splicing x).
        private SExprBase ReadQuoted()
        {
            var (line, column) = (_line, _column);
            Symbol head;
            switch (_text[_pos])
            {
                case '\'':
                    head = QuoteSymbol;
                    SkipTo(_pos + 1);
                    break;
                case '`':
                    head = QuasiquoteSymbol;
                    SkipTo(_pos + 1);
                    break;
                default:
                    var splicing = _pos + 1 < _text.Length && _text[_pos + 1] == '@';
                    head = splicing ? UnquoteSplicingSymbol : UnquoteSymbol;
                    SkipTo(_pos + (splicing ? 2 : 1));
                    break;
            }

            SkipTrivia();
            if (AtEnd || _text[_pos] == ')')
                throw new ParseException($"Expected an expression after '{head.Name}' prefix", line, column);
            var inner = ReadExpr();
            return new List(ImmutableArray.Create<SExprBase>(head, inner));
        }

        public SExprBase ReadExpr()
        {
            switch (_text[_pos])
            {
                case '(': return ReadList();
                case ')': throw Error("Unexpected ')'");
                case '"': return ReadString();
                case '\'' or '`' or ',': return ReadQuoted();
                case '#' when _pos + 1 < _text.Length && _text[_pos + 1] == '\\': return ReadCharacter();
                default: return ReadAtom();
            }
        }

        private SExprBase ReadList()
        {
            var (line, column) = (_line, _column);
            SkipTo(_pos + 1); // (
            var start = _stack.Count;
            while (true)
            {
                SkipTrivia();
                if (AtEnd) throw new ParseException("Unterminated list, missing ')'", line, column);
                if (_text[_pos] == ')')
                {
                    SkipTo(_pos + 1);
                    var count = _stack.Count - start;
                    if (count == 0) return EmptyList;
                    var items = ImmutableArray.Create(CollectionsMarshal.AsSpan(_stack).Slice(start, count));
                    _stack.RemoveRange(start, count);
                    return new List(items);
                }
                _stack.Add(ReadExpr());
            }
        }

        private SExprBase ReadString()
        {
            var (line, column) = (_line, _column);
            var contentStart = _pos + 1;

            // Pass 1: find the closing quote, validate escapes and compute the unescaped length.
            var i = contentStart;
            var length = 0;
            var hasEscape = false;
            while (true)
            {
                if (i >= _text.Length) throw new ParseException("Unterminated string", line, column);
                var c = _text[i];
                if (c == '"') break;
                if (c == '\\')
                {
                    hasEscape = true;
                    if (i + 1 >= _text.Length) throw new ParseException("Unterminated string", line, column);
                    var escaped = _text[i + 1];
                    if (escaped == 'u')
                    {
                        if (!TryReadUnicodeEscape(_text, i, out var codePoint, out var consumed))
                        {
                            SkipTo(i + 2);
                            throw Error("Invalid \\u escape; expected \\uXXXX or \\u{X...} with a valid code point");
                        }
                        i += consumed;
                        length += codePoint > 0xFFFF ? 2 : 1;
                        continue;
                    }
                    if (escaped is not ('\\' or '"' or 'n' or 'r' or 't'))
                    {
                        SkipTo(i + 2);
                        throw Error($"Unknown escape sequence '\\{escaped}'");
                    }
                    i += 2;
                }
                else i++;
                length++;
            }

            var content = _text[contentStart..i];
            // Pass 2: a single allocation for the resulting string.
            var value = !hasEscape
                ? content.ToString()
                : string.Create(length, content, static (dest, src) =>
                {
                    var d = 0;
                    for (var s = 0; s < src.Length; s++)
                    {
                        var c = src[s];
                        if (c == '\\' && src[s + 1] == 'u')
                        {
                            TryReadUnicodeEscape(src, s, out var codePoint, out var consumed);
                            s += consumed - 1;
                            if (codePoint > 0xFFFF) d += new Rune(codePoint).EncodeToUtf16(dest[d..]);
                            else dest[d++] = (char)codePoint;
                            continue;
                        }
                        if (c == '\\')
                        {
                            c = src[++s] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var other => other };
                        }
                        dest[d++] = c;
                    }
                });
            SkipTo(i + 1);
            return new StringValue(value);
        }

        // #\a  #\(  #\😀  #\space  #\newline  #\tab  #\return  #\nul  #\x41 (1-6 hex digits, a code point)
        private SExprBase ReadCharacter()
        {
            var (line, column) = (_line, _column);
            var start = _pos + 2;
            if (start >= _text.Length) throw new ParseException("Incomplete character literal", line, column);

            if (Rune.DecodeFromUtf16(_text[start..], out var first, out var firstLength) != OperationStatus.Done)
                throw new ParseException("Invalid UTF-16 in character literal", line, column);

            // Only letters start a multi-character name; anything else (including delimiters such as '(') is itself.
            var end = start + firstLength;
            if (Rune.IsLetter(first))
                while (end < _text.Length && !IsDelimiter(_text[end])) end++;

            var name = _text[start..end];
            Rune value;
            if (name.Length == firstLength) value = first;
            else if (name is "space") value = new Rune(' ');
            else if (name is "newline") value = new Rune('\n');
            else if (name is "tab") value = new Rune('\t');
            else if (name is "return") value = new Rune('\r');
            else if (name is "nul") value = new Rune('\0');
            else if (name[0] == 'x' && name.Length <= 7 &&
                     int.TryParse(name[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) &&
                     Rune.TryCreate(code, out var coded))
                value = coded;
            else throw new ParseException($"Unknown character name '#\\{name}'", line, column);

            SkipTo(end);
            return MakeChar(value);
        }

        private SExprBase ReadAtom()
        {
            var (line, column) = (_line, _column);
            var end = _pos;
            while (end < _text.Length && !IsDelimiter(_text[end])) end++;
            var token = _text[_pos..end];
            SkipTo(end);

            if (token.Length > 1 && token[0] == '#' && token[1] == '#') return ReadSymbolicValue(token, line, column);

            switch (Classify(token))
            {
                case TokenKind.Integer:
                    return long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)
                        ? MakeInt(l)
                        : new BigIntValue(BigInteger.Parse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
                case TokenKind.BigInt:
                    return new BigIntValue(
                        BigInteger.Parse(token[..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
                case TokenKind.Ratio:
                {
                    var slash = token.IndexOf('/');
                    var numerator = BigInteger.Parse(token[..slash], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                    var denominator = BigInteger.Parse(token[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture);
                    return denominator.IsZero
                        ? throw new ParseException($"Division by zero in ratio '{token}'", line, column)
                        : Numbers.Ratio(numerator, denominator);
                }
                case TokenKind.Hex:
                    return RadixInteger(token, 16, (token[0] is '+' or '-' ? 1 : 0) + 2, line, column);
                case TokenKind.Radix:
                {
                    var r = token.IndexOfAny('r', 'R');
                    var radix = int.Parse(token[(token[0] is '+' or '-' ? 1 : 0)..r], CultureInfo.InvariantCulture);
                    return radix is >= 2 and <= 36
                        ? RadixInteger(token, radix, r + 1, line, column)
                        : throw new ParseException($"Radix {radix} is out of range (2-36) in '{token}'", line, column);
                }
                case TokenKind.Decimal:
                    return decimal.TryParse(token[..^1], FloatingStyles, CultureInfo.InvariantCulture, out var d)
                        ? new DecimalValue(d)
                        : throw new ParseException($"Decimal '{token}' is out of range", line, column);
                case TokenKind.Float:
                    return float.TryParse(token[..^1], FloatingStyles, CultureInfo.InvariantCulture, out var f)
                           && float.IsFinite(f)
                        ? new FloatValue(f)
                        : throw new ParseException($"Float '{token}' is out of range", line, column);
                case TokenKind.Double:
                    return double.TryParse(token, FloatingStyles, CultureInfo.InvariantCulture, out var dbl)
                           && double.IsFinite(dbl)
                        ? new DoubleValue(dbl)
                        : throw new ParseException($"Double '{token}' is out of range", line, column);
                case TokenKind.Byte:
                    return byte.TryParse(token[..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var b)
                        ? Bytes[b]
                        : throw new ParseException($"Byte '{token}' is out of range (0-255)", line, column);
                default:
                    return ReadNameOrConstant(token, line, column);
            }
        }

        // Anything that is not a number: nil/true/false, keywords, and (package-qualified) symbols. Case-sensitive.
        private static AtomBase ReadNameOrConstant(ReadOnlySpan<char> token, int line, int column)
        {
            if (token is "nil") return NilValue.Instance;
            if (token is "true") return BooleanValue.True;
            if (token is "false") return BooleanValue.False;

            if (token[0] == ':')
            {
                var name = token[1..];
                if (name.IsEmpty) throw new ParseException("A keyword needs a name after ':'", line, column);
                if (name.Contains(':'))
                    throw new ParseException($"Invalid keyword '{token}'; a keyword cannot contain another ':'", line, column);
                return InternKeyword(name);
            }

            if (token.Contains(':') && !TrySplitQualified(token, out _, out _))
                throw new ParseException(
                    $"Invalid package-qualified symbol '{token}'; expected pkg:name or pkg::name", line, column);

            return InternSymbol(token);
        }

        private static AtomBase ReadSymbolicValue(ReadOnlySpan<char> token, int line, int column) => token switch
        {
            "##NaN" => new DoubleValue(double.NaN),
            "##Inf" => new DoubleValue(double.PositiveInfinity),
            "##-Inf" => new DoubleValue(double.NegativeInfinity),
            _ => throw new ParseException($"Unknown symbolic value '{token}'", line, column)
        };

        // Parses the digits after <paramref name="digitsStart"/> in the given radix, honoring a leading sign.
        // Values that do not fit in a long become big integers.
        private static AtomBase RadixInteger(ReadOnlySpan<char> token, int radix, int digitsStart, int line, int column)
        {
            var negative = token[0] == '-';
            var digits = token[digitsStart..];
            if (digits.IsEmpty) throw new ParseException($"Invalid number '{token}'", line, column);

            ulong accumulator = 0;
            BigInteger big = default;
            var overflowed = false;
            foreach (var c in digits)
            {
                var digit = DigitValue(c);
                if (digit < 0 || digit >= radix)
                    throw new ParseException($"Invalid digit '{c}' for radix {radix} in '{token}'", line, column);

                if (!overflowed && accumulator <= (ulong.MaxValue - (ulong)digit) / (ulong)radix)
                {
                    accumulator = accumulator * (ulong)radix + (ulong)digit;
                    continue;
                }

                if (!overflowed)
                {
                    big = accumulator;
                    overflowed = true;
                }
                big = big * radix + digit;
            }

            if (!overflowed && accumulator <= long.MaxValue)
                return MakeInt(negative ? -(long)accumulator : (long)accumulator);

            if (!overflowed) big = accumulator;
            return Numbers.Integer(negative ? -big : big);
        }

        private static int DigitValue(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'z' => c - 'a' + 10,
            >= 'A' and <= 'Z' => c - 'A' + 10,
            _ => -1
        };

        private static bool IsDelimiter(char c) => char.IsWhiteSpace(c) || c is '(' or ')' or '"' or ';' or '\'' or '`' or ',';

        private const NumberStyles FloatingStyles =
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

        private enum TokenKind { Symbol, Integer, BigInt, Ratio, Hex, Radix, Decimal, Float, Double, Byte }

        // Equivalent to (digits are ASCII 0-9 only; anything that matches none of these is a symbol):
        //   integer  ^[+-]?\d+$                      big integer  ^[+-]?\d+N$
        //   ratio    ^[+-]?\d+/\d+$                  byte         ^[+-]?\d+b$
        //   hex      ^[+-]?0[xX].+$                   radix        ^[+-]?\d{1,2}[rR].+$   (digits validated later)
        //   double   ^[+-]?(\d+\.\d*|\.\d+|\d+(?=[eE]))([eE][+-]?\d+)?$   (needs a point or an exponent)
        //   float    ^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?f$
        //   decimal  ^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?M$
        private static TokenKind Classify(ReadOnlySpan<char> token)
        {
            var i = 0;
            if (token.Length > 0 && token[0] is '+' or '-') i++;

            var intStart = i;
            while (i < token.Length && IsDigit(token[i])) i++;
            var intDigits = i - intStart;
            if (i == token.Length) return intDigits > 0 ? TokenKind.Integer : TokenKind.Symbol;

            if (intDigits > 0)
            {
                var c = token[i];
                var last = i == token.Length - 1;
                if (last && c == 'b') return TokenKind.Byte;
                if (last && c == 'N') return TokenKind.BigInt;
                if (c == '/')
                {
                    var j = i + 1;
                    while (j < token.Length && IsDigit(token[j])) j++;
                    return j == token.Length && j > i + 1 ? TokenKind.Ratio : TokenKind.Symbol;
                }
                if (c is 'x' or 'X' && intDigits == 1 && token[intStart] == '0' && !last) return TokenKind.Hex;
                if (c is 'r' or 'R' && intDigits <= 2 && !last) return TokenKind.Radix;
            }

            var hasPoint = false;
            var fracDigits = 0;
            if (token[i] == '.')
            {
                hasPoint = true;
                i++;
                var fracStart = i;
                while (i < token.Length && IsDigit(token[i])) i++;
                fracDigits = i - fracStart;
            }

            if (intDigits + fracDigits == 0) return TokenKind.Symbol;

            var hasExponent = false;
            if (i < token.Length && token[i] is 'e' or 'E')
            {
                var j = i + 1;
                if (j < token.Length && token[j] is '+' or '-') j++;
                var expStart = j;
                while (j < token.Length && IsDigit(token[j])) j++;
                if (j == expStart) return TokenKind.Symbol;
                hasExponent = true;
                i = j;
            }

            if (i == token.Length) return hasPoint || hasExponent ? TokenKind.Double : TokenKind.Symbol;
            if (i != token.Length - 1) return TokenKind.Symbol;
            return token[i] switch
            {
                'f' => TokenKind.Float,
                'M' => TokenKind.Decimal,
                _ => TokenKind.Symbol
            };
        }

        private static bool IsDigit(char c) => c is >= '0' and <= '9';
    }
}
