using System.Text;

namespace Lispish.Rewrite;

internal sealed class ReadException(string message, int offset) : Exception(message)
{
    public int Offset => offset;
}

/// <summary>Reads the syntax before 0.4.0, keeping where each thing starts and ends.</summary>
internal sealed class Reader
{
    private readonly string _text;
    private int _at;

    private bool _partial;

    private Reader(string text) => _text = text;

    public List<Span> Comments { get; } = [];

    public static IReadOnlyList<Node> Read(string text) => Read(text, out _);

    /// <param name="partial">Whether the text may stop part way through lists and a string.</param>
    public static IReadOnlyList<Node> Read(string text, out IReadOnlyList<Span> comments, bool partial = false)
    {
        var reader = new Reader(text) { _partial = partial };
        var nodes = new List<Node>();
        reader.SkipTrivia();
        while (!reader.AtEnd)
        {
            nodes.Add(reader.ReadNode(0));
            reader.SkipTrivia();
        }

        comments = reader.Comments;
        return nodes;
    }

    private bool AtEnd => _at >= _text.Length;

    private char Peek(int ahead) => _at + ahead < _text.Length ? _text[_at + ahead] : '\0';

    private void SkipTrivia()
    {
        while (!AtEnd)
        {
            var start = _at;
            if (char.IsWhiteSpace(_text[_at])) _at++;
            else if (_text[_at] == ';')
            {
                var end = _text.IndexOf('\n', _at);
                _at = end < 0 ? _text.Length : end;
                Comments.Add(new Span(start, _at));
            }
            else if (_text[_at] == '#' && Peek(1) == '|')
            {
                SkipBlockComment();
                Comments.Add(new Span(start, _at));
            }
            else return;
        }
    }

    private void SkipBlockComment()
    {
        var start = _at;
        var depth = 0;
        do
        {
            if (_at + 1 >= _text.Length) throw new ReadException("unterminated block comment", start);
            if (_text[_at] == '|' && _text[_at + 1] == '#') { depth--; _at += 2; }
            else if (_text[_at] == '#' && _text[_at + 1] == '|') { depth++; _at += 2; }
            else _at++;
        } while (depth > 0);
    }

    private Node ReadNode(int depth)
    {
        if (depth > 1000) throw new ReadException("nested too deeply", _at);
        var start = _at;
        switch (_text[_at])
        {
            case '(': return ReadItems(NodeKind.List, start, 1, ')', depth);
            case ')' or '}': throw new ReadException($"unexpected {_text[_at]}", _at);
            case '{': return ReadItems(NodeKind.Map, start, 1, '}', depth);
            case '"': return ReadString(start);
            case '\'' or '`': return ReadPrefix(start, 1, depth);
            case ',': return ReadPrefix(start, Peek(1) == '@' ? 2 : 1, depth);
            case '#' when Peek(1) == '{': return ReadItems(NodeKind.Set, start, 2, '}', depth);
            case '#' when Peek(1) == '(': return ReadItems(NodeKind.Vector, start, 2, ')', depth);
            case '#' when Peek(1) is 'C' or 'c' && Peek(2) == '(':
                return ReadItems(NodeKind.Complex, start, 3, ')', depth);
            case '#' when Peek(1) == '\'': return ReadPrefix(start, 2, depth);
            case '#' when Peek(1) == '\\': return ReadCharacter(start);
            default: return ReadAtom(start);
        }
    }

    private Node ReadItems(NodeKind kind, int start, int opening, char close, int depth)
    {
        _at += opening;
        var items = new List<Node>();
        while (true)
        {
            SkipTrivia();
            if (AtEnd)
                return _partial
                    ? new Node(kind, start, _at, "", items) { Closed = false }
                    : throw new ReadException($"missing {close}", start);
            if (_text[_at] == close)
            {
                _at++;
                return new Node(kind, start, _at, "", items);
            }

            items.Add(ReadNode(depth + 1));
        }
    }

    private Node ReadPrefix(int start, int length, int depth)
    {
        var prefix = _text.Substring(start, length);
        _at += length;
        SkipTrivia();
        if (AtEnd || _text[_at] == ')') throw new ReadException($"nothing after {prefix}", start);
        var inner = ReadNode(depth + 1);
        return new Node(NodeKind.Prefix, start, inner.End, prefix, [inner]);
    }

    private Node ReadString(int start)
    {
        for (_at++; !AtEnd; _at++)
        {
            if (_text[_at] == '\\') _at++;
            else if (_text[_at] == '"')
            {
                _at++;
                return Leaf(NodeKind.String, start);
            }
        }

        if (!_partial) throw new ReadException("unterminated string", start);
        _at = _text.Length;
        return Leaf(NodeKind.String, start);
    }

    private Node ReadCharacter(int start)
    {
        _at += 2;
        if (AtEnd || Rune.DecodeFromUtf16(_text.AsSpan(_at), out var first, out var length) != System.Buffers.OperationStatus.Done)
            throw new ReadException("incomplete character", start);
        _at += length;
        if (Rune.IsLetter(first))
            while (!AtEnd && !IsDelimiter(_text[_at]))
                _at++;
        return Leaf(NodeKind.Character, start);
    }

    private Node ReadAtom(int start)
    {
        while (!AtEnd && (!IsDelimiter(_text[_at]) || IsGenericComma(_text, _at))) _at++;
        return Leaf(NodeKind.Atom, start);
    }

    private Node Leaf(NodeKind kind, int start) => new(kind, start, _at, _text[start.._at], []);

    private static bool IsDelimiter(char c) =>
        char.IsWhiteSpace(c) || c is '(' or ')' or '{' or '}' or '"' or ';' or '\'' or '`' or ',';

    // A copy of TypeNames.IsGenericComma, as the tool does not depend on the parser that is about to change.
    private static bool IsGenericComma(string text, int comma)
    {
        if (text[comma] != ',') return false;
        var open = comma - 1;
        for (var depth = 0; open >= 0 && IsNamePart(text[open]); open--)
        {
            if (text[open] == '>') depth++;
            else if (text[open] == '<' && depth-- == 0) break;
        }

        if (open <= 0 || text[open] != '<' || !char.IsLetterOrDigit(text[open - 1])) return false;

        for (int i = comma, depth = 1; i < text.Length && IsNamePart(text[i]); i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>' && --depth == 0) return true;
        }

        return false;
    }

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c is '.' or '_' or '+' or ',' or '<' or '>';
}
