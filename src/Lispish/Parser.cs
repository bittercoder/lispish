using System.Collections.Immutable;
using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Text;

namespace Lispish;

internal enum ParseErrorKind
{
    Other,

    /// <summary>The text stopped part way through a form.</summary>
    Incomplete,

    /// <summary>Something is there that closes nothing.</summary>
    Unexpected
}

public class ParseException(string message, int line, int column)
    : Exception($"{message} (line {line}, column {column})")
{
    public int Line { get; } = line;
    public int Column { get; } = column;

    /// <summary>The message without the position suffix.</summary>
    public string Detail { get; } = message;

    /// <summary>The text that did not parse, when what threw this kept it.</summary>
    internal SourceText? Code { get; set; }

    /// <summary>The reader that could not read it, if not the Lispish one.</summary>
    internal ILispReader? Reader { get; set; }

    internal ParseErrorKind Kind { get; init; }

    /// <summary>The closing bracket that would take the text further, where one is what it lacks.</summary>
    internal char? Missing { get; init; }

    public Diagnostic Diagnostic => (Reader ?? Readers.Lispish).Describe(this);
}

/// <summary>
/// Parses text into s-expressions.
/// Syntax (Clojure-style numbers):
/// <list type="bullet">
/// <item>integers <c>42</c>, <c>-7</c>, hex <c>0xFF</c>, radix <c>2r1010</c> (<c>long</c>, promoted to big integers when too large)</item>
/// <item>big integers <c>42N</c>; ratios <c>1/2</c> (reduced; <c>4/2</c> reads as <c>2</c>)</item>
/// <item>doubles <c>1.5</c>, <c>3.</c>, <c>1e3</c>, <c>1.5e-3</c>, <c>##NaN</c>, <c>##Inf</c>, <c>##-Inf</c></item>
/// <item>decimals <c>1.5M</c>, <c>42M</c>; floats <c>1.5f</c>; bytes <c>255b</c></item>
/// <item>characters <c>\a</c> or <c>#\a</c>, <c>#\😀</c>, <c>#\space</c>, <c>#\x41</c>; strings <c>"a\n"</c></item>
/// <item><c>nil</c>, <c>true</c>, <c>false</c>; keywords <c>:a</c></item>
/// <item>symbols <c>foo</c>, <c>+</c> (case-sensitive), package-qualified <c>pkg:name</c> and <c>pkg::name</c></item>
/// <item>lists <c>(a b)</c> and vectors <c>[a b]</c>; commas are whitespace</item>
/// <item>quoting <c>'x</c>, <c>`x</c>, <c>~x</c>, <c>~@x</c>, which read as <c>(quote x)</c>, <c>(quasiquote x)</c>,
/// <c>(unquote x)</c> and <c>(unquote-splicing x)</c>, and <c>@x</c> reads as <c>(deref x)</c></item>
/// <item>functions <c>#(f % %2 %&amp;)</c>, which read as <c>(lisp/fn [% %2 &amp; %&amp;] (f % %2 %&amp;))</c></item>
/// <item><c>;</c> line comments and nestable <c>#| ... |#</c> block comments</item>
/// <item>string escapes <c>\\ \" \n \r \t</c>, <c>\uXXXX</c> (a UTF-16 unit) and <c>\u{X...}</c> (a code point)</item>
/// </list>
/// </summary>
/// <remarks>
/// Allocation-conscious: the parser works over spans and allocates only the AST itself, namely one node per
/// occurrence (each records its source position), one cell per list item and one string per string literal.
/// Symbol and keyword names (and package names) are interned, so repeated names share one string.
/// </remarks>
public static partial class Parser
{
    /// <summary>Parses exactly one expression; anything other than trailing whitespace/comments is an error.</summary>
    public static SExprBase Parse(string text) => Readers.Lispish.ReadOne(text);

    /// <summary>
    /// Parses zero or more top-level expressions. A top-level require of a module that brings its own reader, such as
    /// lispish.common-lisp, changes how what follows it is read.
    /// </summary>
    public static IReadOnlyList<SExprBase> ParseAll(string text) => ParseAll(text, 0, 0);

    // The positions say which file or entry the text is, as SourceStore numbers them.
    internal static IReadOnlyList<SExprBase> ParseAll(string text, int file, int entry) =>
        SourceReading.ReadAll(text, file, entry).Forms;

    /// <summary>
    /// Where the expression starting at an index ends, or null if there is none to read there. The parser records only
    /// where each starts.
    /// </summary>
    internal static int? EndOfExpression(string text, int start) => SourceReading.At(text, start).EndOfExpression(text, start);

    internal static int? EndOfExpression(SourceText source, int start) =>
        SourceReading.At(source, start).EndOfExpression(source.Text, start);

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

    // Names are interned for the life of the process, so repeated symbols and keywords share one string. Lookup by
    // span avoids allocating a string for names that have been seen before.
    private static readonly ConcurrentDictionary<string, string> Names = new();
    private static readonly ConcurrentDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> NameLookup =
        Names.GetAlternateLookup<ReadOnlySpan<char>>();

    private static string InternName(ReadOnlySpan<char> text)
    {
        if (NameLookup.TryGetValue(text, out var existing)) return existing;
        var name = text.ToString();
        return Names.GetOrAdd(name, name);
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

    private static Symbol MakeSymbol(ReadOnlySpan<char> token, SourcePosition position)
    {
        if (!token.Contains(':')) return new Symbol(InternName(token)) { Position = position };
        TrySplitQualified(token, out var packageLength, out var nameStart);
        return new Symbol(InternName(token[nameStart..]), InternName(token[..packageLength]), nameStart - packageLength == 2)
        {
            Position = position
        };
    }

    // The length of the [] or [,] that the text starts with, which is part of the name of an array type, or 0.
    internal static int ArraySuffix(ReadOnlySpan<char> text)
    {
        if (text is not ['[', ..]) return 0;
        var close = 1;
        while (close < text.Length && text[close] == ',') close++;
        return close < text.Length && text[close] == ']' ? close + 1 : 0;
    }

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

    private ref struct Cursor(string text, List<SExprBase> stack, SExpressionReader reader, TextPoint start)
    {
        private readonly ReadOnlySpan<char> _text = text;
        private readonly List<SExprBase> _stack = stack;
        private int _pos = start.Offset;
        private int _line = start.Line;
        private int _column = start.Column;
        private int _nesting;
        private Dictionary<int, string>? _arguments; // those of the #() being read, by number

        private readonly bool IsLispish => reader.Dialect == Dialect.Lispish;

        // Far past what anyone writes, and little enough to be read and evaluated on a host's own threads.
        private const int MaxNesting = 1000;

        public int File { private get; init; }
        public int Entry { private get; init; }

        public readonly bool AtEnd => _pos >= _text.Length;

        public readonly int Offset => _pos;

        public readonly TextPoint Point => new(_pos, _line, _column);

        private readonly SourcePosition Pos(int line, int column) => SourcePosition.At(line, column, File, Entry, reader.KeepsOldForms);

        public readonly ParseException Error(string message, ParseErrorKind kind = ParseErrorKind.Other) =>
            new(message, _line, _column) { Kind = kind };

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
                if (char.IsWhiteSpace(c) || c == ',' && IsLispish) SkipTo(_pos + 1);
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
                if (i + 1 >= _text.Length) throw new ParseException("Unterminated block comment", line, column) { Kind = ParseErrorKind.Incomplete };
                if (_text[i] == '|' && _text[i + 1] == '#') { depth--; i += 2; }
                else if (_text[i] == '#' && _text[i + 1] == '|') { depth++; i += 2; }
                else i++;
            }
            SkipTo(i);
        }

        // 'x  `x  ,x  ,@x (in Common Lisp)  ~x  ~@x  @x become (quote x), (quasiquote x), (unquote x), (unquote-splicing x) and (deref x).
        private SExprBase ReadQuoted()
        {
            var (line, column) = (_line, _column);
            var splicing = _text[_pos] is ',' or '~' && _pos + 1 < _text.Length && _text[_pos + 1] == '@';
            var head = _text[_pos] switch
            {
                '\'' => "quote",
                '`' => "quasiquote",
                '@' => "deref",
                _ => splicing ? "unquote-splicing" : "unquote"
            };
            var written = _text.Slice(_pos, splicing ? 2 : 1);
            SkipTo(_pos + written.Length);

            SkipTrivia();
            if (AtEnd || _text[_pos] is ')' or ']' or '}')
            {
                var what = written is "~" or "~@" or "@" ? written.ToString() : $"'{head}' prefix";
                throw new ParseException($"Expected an expression after {what}", line, column);
            }

            Enter();
            var inner = ReadExpr();
            _nesting--;
            var position = Pos(line, column);
            // The synthesized head takes the prefix's position.
            var symbol = new Symbol(InternName(head)) { Position = position };
            return List.Cons(symbol, List.Cons(inner, List.Empty), position);
        }

        // The reader is used only for where it gets to, so lines and columns are not right.
        public int EndOfExpression(int start)
        {
            _pos = start;
            ReadExpr();
            return _pos;
        }

        // Lists are read by recursing, and running out of stack would end the process. A few levels are read however
        // little is left, as showing an error reads its expression from where the error was caught, which is as deep as
        // it was thrown.
        private void Enter()
        {
            if (++_nesting > MaxNesting || _nesting > 32
                && !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
                throw Error("The code is nested too deeply");
        }

        public SExprBase ReadExpr()
        {
            switch (_text[_pos])
            {
                case '(': return ReadList();
                case ')': throw Error("Unexpected ')'", ParseErrorKind.Unexpected);
                case '}': throw Error("Unexpected '}'", ParseErrorKind.Unexpected);
                case '{': return ReadMap();
                case '[': return ReadSquareVector();
                case ']': throw Error("Unexpected ']'", ParseErrorKind.Unexpected);
                case '#' when _pos + 1 < _text.Length && _text[_pos + 1] == '{': return ReadSet();
                case '"': return ReadString();
                case '\'' or '`': return ReadQuoted();
                case ',' when !IsLispish: return ReadQuoted();
                case '~' or '@' when reader.Dialect == Dialect.Lispish: return ReadQuoted();
                case '\\': return ReadCharacter(prefix: 1);
                case '#' when _pos + 1 < _text.Length && _text[_pos + 1] == '\\':
                    return reader.Dialect == Dialect.CommonLisp ? ReadCharacter(prefix: 2) : throw HashCharacter();
                case '#' when _pos + 1 < _text.Length && _text[_pos + 1] == '(':
                    return IsLispish ? ReadFunction() : ReadVector();
                case '#' when _pos + 2 < _text.Length && _text[_pos + 1] is 'C' or 'c' && _text[_pos + 2] == '(':
                    return ReadComplex();
                // #'f is f: Lispish is a Lisp-1, so a function is named by its symbol, as it is in Common Lisp's #'.
                case '#' when _pos + 2 < _text.Length && _text[_pos + 1] == '\'':
                    SkipTo(_pos + 2);
                    return ReadExpr();
                default: return ReadAtom();
            }
        }

        private ParseException HashCharacter()
        {
            var (start, line, column) = (_pos, _line, _column);
            ReadCharacter(prefix: 2);
            var written = _text[start.._pos];
            var character = written[2..];
            if (character.Length != 1 || !char.IsWhiteSpace(character[0]))
                return new ParseException($"{written} is written {written[1..]}", line, column);

            // Only a name says which whitespace is meant, as \ before it alone does not read.
            var (what, name) = character[0] switch
            {
                ' ' => ("a space", "space"),
                '\n' => ("a newline", "newline"),
                '\t' => ("a tab", "tab"),
                '\r' => ("a return", "return"),
                var other => ("whitespace", $"u{(int)other:X4}")
            };
            return new ParseException($"#\\ and {what} is written \\{name}", line, column);
        }

        // #(f % %2) is (lisp/fn [% %2] (f % %2)).
        private SExprBase ReadFunction()
        {
            var (line, column) = (_line, _column);
            if (_arguments is not null) throw new ParseException("#() cannot be written inside another #()", line, column);

            _arguments = [];
            SkipTo(_pos + 1);
            var body = (List)ReadList();
            var arguments = _arguments;
            _arguments = null;
            if (body is { IsEmpty: false, First: var head and (IntValue or BigIntValue or RatioValue or FloatValue
                    or DoubleValue or DecimalValue or ByteValue or StringValue or CharacterValue or BooleanValue
                    or NilValue or DotNetObject) })
                throw new ParseException($"#(...) is a function, and {head.ToSyntax()} cannot be called",
                    head.Position.Line, head.Position.Column);

            var position = Pos(line, column);
            AddArgumentsInStrings(body, arguments);
            // The parameters have no positions, being written nowhere; only the vector is placed, at the #.
            var parameters = new VectorValue([.. ReaderFunction.Parameters(arguments)]) { Position = position };
            var fn = new Symbol(InternName(ReaderFunction.Head)) { Position = position };
            return List.Cons(fn, List.Cons(parameters, List.Cons(body, List.Empty)), position);
        }

        private SExprBase Argument(Symbol symbol)
        {
            var number = ReaderFunction.ArgumentNumber(symbol.Name) ?? throw new ParseException(
                $"{symbol.Name} is not an argument of #()", symbol.Position.Line, symbol.Position.Column);
            if (_arguments!.TryAdd(number, symbol.Name)) return symbol;
            var first = _arguments[number];
            return first == symbol.Name ? symbol : symbol with { Name = first };
        }

        // What a $ string has in its braces is not read until it runs, so its arguments are looked for here.
        private readonly void AddArgumentsInStrings(SExprBase code, Dictionary<int, string> arguments)
        {
            if (code is VectorValue vector)
            {
                foreach (var item in vector.Items) AddArgumentsInStrings(item, arguments);
                return;
            }

            if (code is not List { IsEmpty: false } list) return;
            foreach (var item in list) AddArgumentsInStrings(item, arguments);
            if (list is not { Count: >= 2, First: Symbol { Package: null, Name: "$" } } || list[1] is not StringValue template)
                return;

            List<SExprBase> expressions;
            try
            {
                expressions = ParseInterpolation(template.Value).Expressions;
            }
            catch (FormatException)
            {
                return; // running the $ says what is wrong with it
            }

            var at = template.Position;
            foreach (var expression in expressions)
                ReaderFunction.EachSymbol(expression, symbol =>
                {
                    if (symbol.Package is not null || ReaderFunction.ArgumentNumber(symbol.Name) is not { } number) return;
                    if (!arguments.TryAdd(number, symbol.Name) && arguments[number] != symbol.Name)
                        throw new ParseException(
                            $"{arguments[number]} and {symbol.Name} are one argument of #(), so a $ string has to write it the same way",
                            at.Line, at.Column);
                });
        }

        // #(1 2 3) is the Common Lisp way to write [1 2 3].
        private SExprBase ReadVector()
        {
            var (line, column) = (_line, _column);
            SkipTo(_pos + 1);
            return VectorValue.Of(((List)ReadList()).ToArray()) with { Position = Pos(line, column) };
        }

        private SExprBase ReadSquareVector()
        {
            var (line, column) = (_line, _column);
            var start = ReadItems(']', "vector");
            var vector = new VectorValue([.. CollectionsMarshal.AsSpan(_stack)[start..]]);
            _stack.RemoveRange(start, _stack.Count - start);
            return vector with { Position = Pos(line, column) };
        }

        // {:a 1 :b 2} is a literal map: its keys and values are not evaluated.
        private SExprBase ReadMap()
        {
            var (line, column) = (_line, _column);
            var start = ReadItems('}', "map");
            if ((_stack.Count - start) % 2 != 0)
                throw new ParseException("A map is written with a value for each key", line, column);
            var map = MapValue.Empty.Items.ToBuilder();
            for (var i = start; i < _stack.Count; i += 2)
            {
                var key = _stack[i];
                if (map.ContainsKey(key))
                    throw new ParseException($"The key {key.ToSyntax()} is in the map twice", key.Position.Line, key.Position.Column);
                map[key] = _stack[i + 1];
            }

            _stack.RemoveRange(start, _stack.Count - start);
            return new MapValue(map.ToImmutable()) { Position = Pos(line, column) };
        }

        // #{1 2 3} is a literal set: its items are not evaluated.
        private SExprBase ReadSet()
        {
            var (line, column) = (_line, _column);
            SkipTo(_pos + 1);
            var start = ReadItems('}', "set");
            var set = ImmutableHashSet.CreateBuilder<SExprBase>();
            for (var i = start; i < _stack.Count; i++)
            {
                var item = _stack[i];
                if (!set.Add(item))
                    throw new ParseException($"The item {item.ToSyntax()} is in the set twice", item.Position.Line, item.Position.Column);
            }

            _stack.RemoveRange(start, _stack.Count - start);
            return new SetValue(set.ToImmutable()) { Position = Pos(line, column) };
        }

        // Reads the expressions up to the closing character, after the opening one that is at the position, on to the
        // stack. Returns where they start there.
        private int ReadItems(char close, string what)
        {
            var (line, column) = (_line, _column);
            Enter();
            SkipTo(_pos + 1);
            var start = _stack.Count;
            while (true)
            {
                SkipTrivia();
                if (AtEnd) throw new ParseException($"Unterminated {what}, missing '{close}'", line, column)
                        { Kind = ParseErrorKind.Incomplete, Missing = close };
                if (_text[_pos] == close)
                {
                    SkipTo(_pos + 1);
                    _nesting--;
                    return start;
                }

                _stack.Add(ReadExpr());
            }
        }

        // #C(re im), a System.Numerics.Complex whose parts are any real numbers.
        private SExprBase ReadComplex()
        {
            var (line, column) = (_line, _column);
            SkipTo(_pos + 2);
            var parts = ReadList() as List;
            if (parts is not { Count: 2 } || !parts.All(p => p is IntValue or BigIntValue or RatioValue or FloatValue
                    or DoubleValue or DecimalValue or ByteValue))
                throw new ParseException("A complex number is written #C(real imaginary), with two real numbers", line, column);
            var items = parts.ToArray();
            return new DotNetObject(new System.Numerics.Complex(Evaluator.ToDouble(items[0]), Evaluator.ToDouble(items[1])))
                { Position = Pos(line, column) };
        }

        private SExprBase ReadList()
        {
            var (line, column) = (_line, _column);
            Enter();
            SkipTo(_pos + 1); // (
            var start = _stack.Count;
            while (true)
            {
                SkipTrivia();
                if (AtEnd) throw new ParseException("Unterminated list, missing ')'", line, column)
                        { Kind = ParseErrorKind.Incomplete, Missing = ')' };
                if (_text[_pos] == ')')
                {
                    SkipTo(_pos + 1);
                    _nesting--;
                    var count = _stack.Count - start;
                    if (count == 0)
                        return new List { Position = Pos(line, column) };
                    // Link the items from the back; the first cell is the list, so it takes the list's position.
                    var rest = List.Empty;
                    for (var i = _stack.Count - 1; i > start; i--) rest = List.Cons(_stack[i], rest);
                    var list = List.Cons(_stack[start], rest, Pos(line, column));
                    _stack.RemoveRange(start, count);
                    return list;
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
                if (i >= _text.Length) throw new ParseException("Unterminated string", line, column) { Kind = ParseErrorKind.Incomplete };
                var c = _text[i];
                if (c == '"') break;
                if (c == '\\')
                {
                    hasEscape = true;
                    if (i + 1 >= _text.Length) throw new ParseException("Unterminated string", line, column) { Kind = ParseErrorKind.Incomplete };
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
            return new StringValue(value) { Position = Pos(line, column) };
        }

        // \a  \(  \😀  \space  \newline  \tab  \return  \nul  \x41 (1-6 hex digits, a code point)  \u03BB (4 hex digits),
        // each of which may have a # before it, as in Common Lisp. Only that way is whitespace itself a character.
        private SExprBase ReadCharacter(int prefix)
        {
            var (line, column) = (_line, _column);
            var start = _pos + prefix;
            var written = _text[_pos..start];
            if (start >= _text.Length || prefix == 1 && char.IsWhiteSpace(_text[start])) throw new ParseException("Incomplete character literal", line, column);

            if (Rune.DecodeFromUtf16(_text[start..], out var first, out var firstLength) != OperationStatus.Done)
                throw new ParseException("Invalid UTF-16 in character literal", line, column);

            // Only letters start a multi-character name; anything else (including delimiters such as '(') is itself.
            var end = start + firstLength;
            if (Rune.IsLetter(first))
                while (end < _text.Length && !IsDelimiter(_text[end])) end++;

            var name = _text[start..end];

            // \u{1F600}, as in a string, would otherwise be read as \u and then a map holding a float.
            if (name is "u" && BracedHex(_text[end..]) is var braced and > 0)
                throw new ParseException($"Unknown character name '{written}u{_text[end..(end + braced)]}'", line, column);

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
            else if (name[0] == 'u' && name.Length == 5 &&
                     int.TryParse(name[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var unit) &&
                     Rune.TryCreate(unit, out var unicode))
                value = unicode;
            else throw new ParseException($"Unknown character name '{written}{name}'", line, column);

            SkipTo(end);
            return new CharacterValue(value) { Position = Pos(line, column) };
        }

        // The length of the {X...} that the text starts with, of 1 to 6 hex digits, or 0 if it does not.
        private static int BracedHex(ReadOnlySpan<char> text)
        {
            if (text is not ['{', ..]) return 0;
            var close = text.IndexOf('}');
            if (close is < 2 or > 7) return 0;
            foreach (var c in text[1..close])
                if (!char.IsAsciiHexDigit(c))
                    return 0;
            return close + 1;
        }

        private SExprBase ReadAtom()
        {
            var (line, column) = (_line, _column);
            var position = Pos(line, column);
            var end = Scanning.EndOfName(_text, _pos, _pos, Scanning.Delimiters);

            var token = _text[_pos..end];
            SkipTo(end);

            if (token.Length > 1 && token[0] == '#' && token[1] == '#') return ReadSymbolicValue(token, position, line, column);

            if (token.Length == 2 && token[0] == '#' && RadixOf(token[1]) > 0)
                throw new ParseException($"Invalid number '{token}'", line, column);
            if (token.Length > 2 && token[0] == '#' && RadixOf(token[1]) is > 0 and var marked)
                return RadixInteger(token[2..], marked, (token.Length > 2 && token[2] is '+' or '-' ? 1 : 0), position, line, column);

            switch (Classify(token))
            {
                case TokenKind.Integer:
                    return long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)
                        ? new IntValue(l) { Position = position }
                        : new BigIntValue(BigInteger.Parse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture))
                            { Position = position };
                case TokenKind.BigInt:
                    return new BigIntValue(
                        BigInteger.Parse(token[..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture))
                        { Position = position };
                case TokenKind.Ratio:
                {
                    var slash = token.IndexOf('/');
                    var numerator = BigInteger.Parse(token[..slash], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                    var denominator = BigInteger.Parse(token[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture);
                    return denominator.IsZero
                        ? throw new ParseException($"Division by zero in ratio '{token}'", line, column)
                        : Numbers.Ratio(numerator, denominator) with { Position = position };
                }
                case TokenKind.Hex:
                    return RadixInteger(token, 16, (token[0] is '+' or '-' ? 1 : 0) + 2, position, line, column);
                case TokenKind.Marked:
                    return RadixInteger(token, RadixOf(token[(token[0] is '+' or '-' ? 1 : 0) + 1]), (token[0] is '+' or '-' ? 1 : 0) + 2, position, line, column);
                case TokenKind.Radix:
                {
                    var r = token.IndexOfAny('r', 'R');
                    var radix = int.Parse(token[(token[0] is '+' or '-' ? 1 : 0)..r], CultureInfo.InvariantCulture);
                    return radix is >= 2 and <= 36
                        ? RadixInteger(token, radix, r + 1, position, line, column)
                        : throw new ParseException($"Radix {radix} is out of range (2-36) in '{token}'", line, column);
                }
                case TokenKind.Decimal:
                    return decimal.TryParse(token[..^1], FloatingStyles, CultureInfo.InvariantCulture, out var d)
                        ? new DecimalValue(d) { Position = position }
                        : throw new ParseException($"Decimal '{token}' is out of range", line, column);
                case TokenKind.Float:
                    return float.TryParse(token[..^1], FloatingStyles, CultureInfo.InvariantCulture, out var f)
                           && float.IsFinite(f)
                        ? new FloatValue(f) { Position = position }
                        : throw new ParseException($"Float '{token}' is out of range", line, column);
                case TokenKind.Double:
                    return double.TryParse(token, FloatingStyles, CultureInfo.InvariantCulture, out var dbl)
                           && double.IsFinite(dbl)
                        ? new DoubleValue(dbl) { Position = position }
                        : throw new ParseException($"Double '{token}' is out of range", line, column);
                case TokenKind.MarkedDouble:
                case TokenKind.MarkedFloat:
                {
                    var exponent = token.IndexOfAny("dDsSfF");
                    var text = string.Concat(token[..exponent], "e", token[(exponent + 1)..]);
                    return Classify(token) == TokenKind.MarkedDouble
                        ? double.TryParse(text, FloatingStyles, CultureInfo.InvariantCulture, out var md) && double.IsFinite(md)
                            ? new DoubleValue(md) { Position = position }
                            : throw new ParseException($"Double '{token}' is out of range", line, column)
                        : float.TryParse(text, FloatingStyles, CultureInfo.InvariantCulture, out var mf) && float.IsFinite(mf)
                            ? new FloatValue(mf) { Position = position }
                            : throw new ParseException($"Float '{token}' is out of range", line, column);
                }
                case TokenKind.Byte:
                    return byte.TryParse(token[..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var b)
                        ? new ByteValue(b) { Position = position }
                        : throw new ParseException($"Byte '{token}' is out of range (0-255)", line, column);
                default:
                    var read = ReadNameOrConstant(token, position, line, column);
                    return _arguments is not null && read is Symbol { Package: null, Name: ['%', ..] } argument
                        ? Argument(argument)
                        : read;
            }
        }

        // Anything that is not a number: nil/true/false, keywords, and (package-qualified) symbols. Case-sensitive.
        private static AtomBase ReadNameOrConstant(ReadOnlySpan<char> token, SourcePosition position, int line, int column)
        {
            if (token is "nil") return NilValue.Instance with { Position = position };
            if (token is "true") return BooleanValue.True with { Position = position };
            if (token is "false") return BooleanValue.False with { Position = position };

            if (token[0] == ':')
            {
                var name = token[1..];
                if (name.IsEmpty) throw new ParseException("A keyword needs a name after ':'", line, column);
                if (name.Contains(':'))
                    throw new ParseException($"Invalid keyword '{token}'; a keyword cannot contain another ':'", line, column);
                return new KeywordValue(InternName(name)) { Position = position };
            }

            if (token.Contains(':') && !TrySplitQualified(token, out _, out _))
                throw new ParseException(
                    $"Invalid package-qualified symbol '{token}'; expected pkg:name or pkg::name", line, column);

            return MakeSymbol(token, position);
        }

        private static AtomBase ReadSymbolicValue(ReadOnlySpan<char> token, SourcePosition position, int line, int column) => token switch
        {
            "##NaN" => new DoubleValue(double.NaN) { Position = position },
            "##Inf" => new DoubleValue(double.PositiveInfinity) { Position = position },
            "##-Inf" => new DoubleValue(double.NegativeInfinity) { Position = position },
            _ => throw new ParseException($"Unknown symbolic value '{token}'", line, column)
        };

        // Parses the digits after <paramref name="digitsStart"/> in the given radix, honoring a leading sign.
        // Values that do not fit in a long become big integers.
        private static AtomBase RadixInteger(ReadOnlySpan<char> token, int radix, int digitsStart, SourcePosition position, int line, int column)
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
                return new IntValue(negative ? -(long)accumulator : (long)accumulator) { Position = position };

            if (!overflowed) big = accumulator;
            return Numbers.Integer(negative ? -big : big) with { Position = position };
        }

        private static int DigitValue(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'z' => c - 'a' + 10,
            >= 'A' and <= 'Z' => c - 'A' + 10,
            _ => -1
        };

        private static bool IsDelimiter(char c) => char.IsWhiteSpace(c) || Scanning.Delimiters.Contains(c);

        private const NumberStyles FloatingStyles =
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

        private enum TokenKind { MarkedDouble, MarkedFloat, Symbol, Integer, BigInt, Ratio, Hex, Marked, Radix, Decimal, Float, Double, Byte }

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
                if (c is 'b' or 'B' or 'o' or 'O' && intDigits == 1 && token[intStart] == '0' && !last
                    && AllDigits(token[(i + 1)..], RadixOf(c))) return TokenKind.Marked;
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
            var marker = i < token.Length ? token[i] : ' ';
            if (marker is 'e' or 'E' or 'd' or 'D' or 's' or 'S' or 'f' or 'F')
            {
                var j = i + 1;
                if (j < token.Length && token[j] is '+' or '-') j++;
                var expStart = j;
                while (j < token.Length && IsDigit(token[j])) j++;
                if (j == expStart && marker is 'e' or 'E') return TokenKind.Symbol;
                if (j == expStart) goto afterExponent; // 1.5f is a float, and 1.5M a decimal
                hasExponent = true;
                i = j;
                // d0 is a double and s0 and f0 are floats, as in Common Lisp.
                if (i == token.Length && marker is not ('e' or 'E')) return marker is 'd' or 'D' ? TokenKind.MarkedDouble : TokenKind.MarkedFloat;
            }

            afterExponent:
            if (i == token.Length) return hasPoint || hasExponent ? TokenKind.Double : TokenKind.Symbol;
            if (i != token.Length - 1) return TokenKind.Symbol;
            return token[i] switch
            {
                'f' => TokenKind.Float,
                'M' => TokenKind.Decimal,
                _ => TokenKind.Symbol
            };
        }

        // The radix that #b, #o and #x (and 0b, 0o and 0x) stand for, or 0.
        private static int RadixOf(char marker) => marker switch
        {
            'b' or 'B' => 2,
            'o' or 'O' => 8,
            'x' or 'X' => 16,
            _ => 0
        };

        private static bool AllDigits(ReadOnlySpan<char> text, int radix)
        {
            foreach (var c in text)
                if (DigitValue(c) is var digit && (digit < 0 || digit >= radix)) return false;
            return true;
        }

        private static bool IsDigit(char c) => c is >= '0' and <= '9';
    }
}
