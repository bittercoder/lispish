using System.Net;
using System.Text;

namespace Lispish;

/// <summary>
/// Finds the table elements in HTML, and nothing else of it. It reads the text once from start to end, takes a tag or a
/// quote that is never closed to run to the end, and closes a row or a cell where the next one starts. It does not repair
/// a page as a browser would.
/// </summary>
internal sealed class HtmlTables
{
    public sealed class Table
    {
        public string? Id;
        public string? Caption;
        public readonly List<Row> Rows = [];

        // While it is being read: whether its last row and cell are open, what part of it that is in, and which.
        internal bool InRow, InCaption;
        internal StringBuilder? Cell;
        internal Section Section = Section.Body;
        internal int Group;
    }

    public enum Section { Head, Body, Foot }

    public sealed record Row(Section Section, int Group, int Line)
    {
        public List<Cell> Cells { get; } = [];
    }

    public sealed class Cell
    {
        public bool IsHeader;
        public int Columns = 1, Rows = 1;
        public string Text = "";
    }

    private static readonly string[] RawElements = ["script", "style", "textarea", "title", "template"];

    private readonly string _html;
    private readonly List<Table> _tables = [];
    private readonly Stack<Table> _open = new();
    private int _at, _counted, _line = 1;

    private HtmlTables(string html) => _html = html;

    /// <summary>The tables, in the order that they start in, with those inside others among them.</summary>
    public static List<Table> Find(string html)
    {
        var reader = new HtmlTables(html);
        reader.Read();
        return reader._tables;
    }

    private void Read()
    {
        var text = 0;
        while (_at < _html.Length)
        {
            var open = _html.IndexOf('<', _at);
            if (open < 0) break;
            var next = open + 1 < _html.Length ? _html[open + 1] : ' ';
            var closing = next == '/' && open + 2 < _html.Length && char.IsAsciiLetter(_html[open + 2]);
            // A < that no tag follows is text.
            if (!(char.IsAsciiLetter(next) || closing || next is '!' or '?'))
            {
                _at = open + 1;
                continue;
            }

            Text(text, open);
            if (next is '!' or '?') Skip(open);
            else if (closing) EndTag(open + 2);
            else StartTag(open + 1);
            text = _at;
        }

        Text(text, _html.Length);
        while (_open.Count > 0) Close(_open.Pop());
    }

    // A comment, a doctype or the like.
    private void Skip(int open)
    {
        var comment = _html.AsSpan(open).StartsWith("<!--");
        var end = comment ? _html.IndexOf("-->", open + 2, StringComparison.Ordinal) : _html.IndexOf('>', open + 1);
        _at = end < 0 ? _html.Length : end + (comment ? 3 : 1);
    }

    private string Name(int from)
    {
        _at = from;
        while (_at < _html.Length && (char.IsAsciiLetterOrDigit(_html[_at]) || _html[_at] == '-')) _at++;
        return _html[from.._at].ToLowerInvariant();
    }

    private void EndTag(int from)
    {
        var name = Name(from);
        var end = _html.IndexOf('>', _at);
        _at = end < 0 ? _html.Length : end + 1;
        if (!_open.TryPeek(out var table)) return;
        switch (name)
        {
            case "table": Close(_open.Pop()); break;
            case "tr": CloseRow(table); break;
            case "td" or "th": CloseCell(table); break;
            case "thead" or "tbody" or "tfoot": Start(table, Section.Body); break;
            case "caption": CloseCaption(table); break;
            case "p" or "div" or "li": Append(table, " "); break;
        }
    }

    private void StartTag(int from)
    {
        var name = Name(from);
        string? id = null;
        int columns = 1, rows = 1;
        // The attributes, up to the > that ends the tag.
        while (true)
        {
            while (_at < _html.Length && (char.IsWhiteSpace(_html[_at]) || _html[_at] == '/')) _at++;
            if (_at >= _html.Length) return;
            if (_html[_at] == '>') break;

            var start = _at++;
            while (_at < _html.Length && !char.IsWhiteSpace(_html[_at]) && _html[_at] is not ('=' or '>' or '/')) _at++;
            var attribute = _html.AsSpan(start, _at - start);
            while (_at < _html.Length && char.IsWhiteSpace(_html[_at])) _at++;
            if (_at >= _html.Length || _html[_at] != '=') continue;
            _at++;
            while (_at < _html.Length && char.IsWhiteSpace(_html[_at])) _at++;
            if (_at >= _html.Length) return;

            int valueStart, valueEnd;
            if (_html[_at] is '"' or '\'')
            {
                valueStart = _at + 1;
                valueEnd = _html.IndexOf(_html[_at], valueStart);
                if (valueEnd < 0)
                {
                    _at = _html.Length;
                    return;
                }

                _at = valueEnd + 1;
            }
            else
            {
                valueStart = _at;
                while (_at < _html.Length && !char.IsWhiteSpace(_html[_at]) && _html[_at] != '>') _at++;
                valueEnd = _at;
            }

            var value = _html.AsSpan(valueStart, valueEnd - valueStart);
            if (attribute.Equals("id", StringComparison.OrdinalIgnoreCase)) id = WebUtility.HtmlDecode(value.ToString());
            // As HTML limits them. A rowspan of 0 is to the end of the part of the table.
            else if (attribute.Equals("colspan", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var across))
                columns = Math.Clamp(across, 1, 1000);
            else if (attribute.Equals("rowspan", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var down))
                rows = down == 0 ? int.MaxValue : Math.Clamp(down, 1, 65534);
        }

        _at++;
        Open(name, id, columns, rows);
    }

    private void Open(string name, string? id, int columns, int rows)
    {
        if (RawElements.Contains(name))
        {
            SkipRaw("</" + name);
            return;
        }

        if (name == "table")
        {
            var started = new Table { Id = id };
            _tables.Add(started);
            _open.Push(started);
            return;
        }

        if (!_open.TryPeek(out var table)) return;
        switch (name)
        {
            case "thead": Start(table, Section.Head); break;
            case "tbody": Start(table, Section.Body); break;
            case "tfoot": Start(table, Section.Foot); break;
            case "caption":
                table.InCaption = true;
                table.Cell = new StringBuilder();
                break;
            case "tr":
                CloseRow(table);
                OpenRow(table);
                break;
            case "td" or "th":
                CloseCaption(table);
                CloseCell(table);
                if (!table.InRow) OpenRow(table);
                table.Rows[^1].Cells.Add(new Cell { IsHeader = name == "th", Columns = columns, Rows = rows });
                table.Cell = new StringBuilder();
                break;
            case "br":
                if (table.Cell is { } cell)
                {
                    if (cell is [.., ' ']) cell.Length--;
                    cell.Append('\n');
                }

                break;
            case "p" or "div" or "li": Append(table, " "); break;
        }
    }

    // Past what is not markup, up to the end tag of the element.
    private void SkipRaw(string end)
    {
        var from = _at;
        while (true)
        {
            var found = _html.IndexOf(end, from, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                _at = _html.Length;
                return;
            }

            from = found + end.Length;
            if (from < _html.Length && !char.IsWhiteSpace(_html[from]) && _html[from] is not ('>' or '/')) continue;
            var close = _html.IndexOf('>', from);
            _at = close < 0 ? _html.Length : close + 1;
            return;
        }
    }

    private void OpenRow(Table table)
    {
        CloseCaption(table);
        // Lines are counted as far as each row, so that the text is read once.
        _line += _html.AsSpan(_counted, _at - _counted).Count('\n');
        _counted = _at;
        table.Rows.Add(new Row(table.Section, table.Group, _line));
        table.InRow = true;
    }

    private static void Start(Table table, Section section)
    {
        CloseRow(table);
        table.Section = section;
        table.Group++;
    }

    private static void Close(Table table)
    {
        CloseCaption(table);
        CloseRow(table);
    }

    private static void CloseRow(Table table)
    {
        CloseCell(table);
        table.InRow = false;
    }

    private static void CloseCell(Table table)
    {
        if (table.InCaption || table.Cell is not { } text) return;
        table.Rows[^1].Cells[^1].Text = Trimmed(text);
        table.Cell = null;
    }

    private static void CloseCaption(Table table)
    {
        if (!table.InCaption) return;
        table.Caption = Trimmed(table.Cell!);
        table.InCaption = false;
        table.Cell = null;
    }

    private static string Trimmed(StringBuilder text) => text.ToString().Trim(' ', '\u00a0');

    private void Text(int from, int to)
    {
        if (to > from && _open.TryPeek(out var table) && table.Cell is not null)
            Append(table, _html.AsSpan(from, to - from));
    }

    // A run of space is one space, as a page shows it, and then what entities stand for is put in.
    private static void Append(Table table, ReadOnlySpan<char> text)
    {
        if (table.Cell is not { } cell) return;
        var collapsed = new StringBuilder(text.Length);
        var spaced = cell is [.., ' ' or '\n'];
        foreach (var c in text)
        {
            if (c is ' ' or '\t' or '\n' or '\r' or '\f')
            {
                if (!spaced) collapsed.Append(' ');
                spaced = true;
            }
            else
            {
                collapsed.Append(c);
                spaced = false;
            }
        }

        cell.Append(WebUtility.HtmlDecode(collapsed.ToString()));
    }
}
