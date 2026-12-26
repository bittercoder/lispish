namespace Lispish.LanguageServer;

/// <summary>Converts between offsets into a text and the line and character positions that LSP uses.</summary>
internal sealed class TextIndex
{
    private readonly string _text;
    private readonly List<int> _lineStarts = [0];

    public TextIndex(string text)
    {
        _text = text;
        for (var i = 0; i < text.Length; i++)
            if (text[i] == '\n') _lineStarts.Add(i + 1);
    }

    /// <summary>The offset of a 0-based line and character, kept within the text.</summary>
    public int Offset(int line, int character)
    {
        if (line < 0) return 0;
        if (line >= _lineStarts.Count) return _text.Length;
        var end = line + 1 < _lineStarts.Count ? _lineStarts[line + 1] - 1 : _text.Length;
        if (line + 1 < _lineStarts.Count && end > _lineStarts[line] && _text[end - 1] == '\r') end--; // \r\n is one break
        return Math.Min(_lineStarts[line] + Math.Max(character, 0), end);
    }

    public int Offset(SourcePosition at) => Offset(at.Line - 1, at.Column - 1);

    /// <summary>The 0-based line and character of an offset.</summary>
    public (int Line, int Character) PositionOf(int offset)
    {
        var line = _lineStarts.BinarySearch(offset);
        if (line < 0) line = ~line - 1;
        return (line, offset - _lineStarts[line]);
    }

    public System.Text.Json.Nodes.JsonObject Range(int start, int end)
    {
        var (startLine, startCharacter) = PositionOf(start);
        var (endLine, endCharacter) = PositionOf(end);
        return new()
        {
            ["start"] = Diagnostics.Position(startLine, startCharacter),
            ["end"] = Diagnostics.Position(endLine, endCharacter)
        };
    }

    /// <summary>The name or other token around an offset, or null if it is in a comment or a string or on no token.</summary>
    public (int Start, int End)? TokenAt(int offset)
    {
        var (start, end) = (offset, offset);
        while (start > 0 && !Highlighter.EndsName(_text, start - 1)) start--;
        while (end < _text.Length && !Highlighter.EndsName(_text, end)) end++;
        start = SourceReaders.Of(_text).SkipPrefixes(start, end);
        if (start == end) return null;
        var style = Highlighter.Classify(_text)[start];
        return style is Style.Comment or Style.Text ? null : (start, end);
    }

    /// <summary>Where the name being typed at an offset begins, or null if it is in a comment or string, or is not a name.</summary>
    public int? NameStart(int offset)
    {
        var start = offset;
        while (start > 0 && !Highlighter.EndsName(_text, start - 1)) start--;
        start = SourceReaders.Of(_text).SkipPrefixes(start, offset);
        if (start == offset || _text[start] is ':' or '#' || char.IsAsciiDigit(_text[start])) return null;
        return Highlighter.Classify(_text[..offset])[offset - 1] is Style.Comment or Style.Text ? null : start;
    }
}
