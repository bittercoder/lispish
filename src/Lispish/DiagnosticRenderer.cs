using System.Globalization;
using System.Text;

namespace Lispish;

/// <summary>
/// Lays out a diagnostic for a person to read: the title, the source with the place underlined, and what else it has to
/// say. Lines are separated by '\n', with none at the end.
/// </summary>
public static class DiagnosticRenderer
{
    private const int TabWidth = 4;
    private const int MaxWidth = 120; // of a line of source, in columns, before it is cut down
    private const int MaxSpan = 6;    // lines of one expression, before its middle is left out

    /// <summary>Shows any exception; one of Lispish's own has its source.</summary>
    public static string Render(Exception error, bool color = false) => error switch
    {
        EvalException e => Render(e.Diagnostic, color),
        ParseException e => Render(e.Diagnostic, color),
        _ => Render(new Diagnostic(error.Message), color)
    };

    public static string Render(Diagnostic diagnostic, bool color = false)
    {
        var page = new Page(color);
        page.Line(page.Red("error") + page.Bold($": {diagnostic.Title}"));

        var labels = new List<(Label Label, bool Primary)>();
        if (diagnostic.Primary is { At.IsKnown: true } primary) labels.Add((primary, true));
        labels.AddRange(diagnostic.Secondary.Where(l => l.At.IsKnown).Select(l => (l, false)));
        // Those in the same source are shown together, the first of them with the primary one.
        foreach (var group in labels.GroupBy(l => SourceStore.Find(l.Label.At) ?? diagnostic.Source))
            Snippet(page, group.Key, [..group]);

        Paragraph(page, diagnostic.Text);
        Value(page, diagnostic.ExpectedIntro, diagnostic.Expected);
        Value(page, diagnostic.ActualIntro, diagnostic.Actual);
        Paragraph(page, diagnostic.Hint);
        Value(page, "Called from:",
            diagnostic.Calls.Count == 0 ? null : string.Join('\n', diagnostic.Calls.Select(Describe)));
        return page.ToString();
    }

    private static string Describe(CalledFrom call)
    {
        if (call.Function is null) return $"... {call.Times} more calls";
        var name = SourceStore.Find(call.At)?.Name ?? call.At.File;
        var times = call.Times > 1 ? $" ({call.Times} times)" : "";
        var place = $"{(name is null ? "input" : Short(name))}:{call.At.Line}:{call.At.Column}";
        return $"{place}, calling {call.Function}{times}";
    }

    private static void Paragraph(Page page, string? text)
    {
        if (text is null) return;
        page.Line("");
        page.Line(text);
    }

    private static void Value(Page page, string intro, string? value)
    {
        if (value is null) return;
        Paragraph(page, intro);
        page.Line("");
        foreach (var line in value.ReplaceLineEndings("\n").Split('\n')) page.Line("    " + line);
    }

    // The lines an expression covers, from its first character to just after its last.
    private sealed record Span(int Line, int Start, int EndLine, int End, string? Text, bool Primary);

    private static void Snippet(Page page, SourceText? source, List<(Label Label, bool Primary)> labels)
    {
        var first = labels[0].Label.At;
        var name = source?.Name is { } path ? Short(path) : first.File is { } file ? Short(file) : null;
        var lines = source?.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToArray() ?? [];
        var spans = labels.Select(l => Locate(source?.Text, lines, l.Label, l.Primary)).OfType<Span>()
            .OrderBy(s => s.Line).ThenBy(s => s.Start).ToList();

        var width = spans.Count == 0 ? 1 : spans.Max(s => s.EndLine).ToString(CultureInfo.InvariantCulture).Length;
        var margin = new string(' ', width + 1);
        var place = name is not null ? $"{name}:{first.Line}:{first.Column}"
            : spans.Count > 0 ? $"input:{first.Line}:{first.Column}"
            : $"line {first.Line}, column {first.Column}";
        page.Line($"{margin}{page.Blue("┌─")} {place}");
        if (spans.Count == 0) return;

        page.Line($"{margin}{page.Blue("│")}");
        var bracketed = spans.Any(s => s.EndLine > s.Line);
        var shownTo = 0;

        // One for each line, so that its text and all the marks under it agree on where it starts.
        (int From, int To) WindowOf(int number) =>
            Window(lines[number - 1], [..spans.Where(s => s.Line == number)]);

        void Source(int number, string bracket)
        {
            var (text, _) = Display(lines[number - 1], 0);
            var (from, to) = WindowOf(number);
            var gutter = number.ToString(CultureInfo.InvariantCulture).PadLeft(width);
            page.Line($"{page.Blue($"{gutter} │")} {bracket}{Cut(text, from, to)}".TrimEnd());
            shownTo = number;
        }

        void Under(string text) => page.Line($"{margin}{page.Blue("│")} {text}".TrimEnd());

        foreach (var span in spans)
        {
            if (shownTo > 0 && span.Line > shownTo + 1) page.Line($"{margin}{page.Blue("⋮")}");
            var indent = bracketed ? "  " : "";
            if (span.EndLine == span.Line)
            {
                if (shownTo != span.Line) Source(span.Line, indent);
                var line = lines[span.Line - 1];
                var start = Display(line, span.Start).Column;
                var length = Math.Max(1, Display(line, span.End).Column - start);
                var from = WindowOf(span.Line).From;
                // The ellipsis stands for the first of the columns cut. A mark too far off to be shown goes at the edge.
                start = Math.Clamp(start - from, 0, MaxWidth - 1);
                length = Math.Min(length, MaxWidth - start);
                var marks = new string(span.Primary ? '^' : '-', length);
                Under($"{indent}{new string(' ', start)}{page.Mark(marks, span.Primary)}{Note(page, span)}");
                continue;
            }

            var count = span.EndLine - span.Line + 1;
            for (var number = span.Line; number <= span.EndLine; number++)
            {
                if (count > MaxSpan && number == span.Line + 3)
                {
                    page.Line($"{margin}{page.Blue("⋮")} {page.Mark("│", span.Primary)}");
                    number = span.EndLine - 2;
                    continue;
                }

                Source(number, page.Mark(number == span.Line ? "╭" : "│", span.Primary) + " ");
            }

            var last = lines[span.EndLine - 1];
            var reach = Math.Clamp(Display(last, span.End).Column - WindowOf(span.EndLine).From - 1, 0, MaxWidth);
            Under(page.Mark($"╰─{new string('─', reach)}{(span.Primary ? '^' : '-')}", span.Primary) + Note(page, span));
        }
    }

    private static string Note(Page page, Span span) =>
        span.Text is null ? "" : " " + page.Mark(span.Text, span.Primary);

    // The end of an expression is not recorded, so the one at the position is read again to find it.
    private static Span? Locate(string? text, string[] lines, Label label, bool primary)
    {
        var (number, column) = (label.At.Line, label.At.Column);
        if (text is null || number > lines.Length || column > lines[number - 1].Length + 1) return null;

        // A mark of a given length is on the one line, even where it is just past the end of it.
        if (label.Length > 0)
            return new Span(number, column - 1, number, column - 1 + label.Length, label.Text, primary);

        var offset = column - 1;
        for (var i = 0; i < number - 1; i++)
        {
            var newline = text.IndexOf('\n', offset - (column - 1));
            offset = newline + 1 + column - 1;
        }

        var end = Parser.EndOfExpression(text, offset);
        var (endLine, lineStart) = (number, offset - (column - 1));
        for (var i = offset; i < end; i++)
        {
            if (text[i] != '\n') continue;
            endLine++;
            lineStart = i + 1;
        }

        // Where there is no expression to read, as for what does not parse, one character is marked.
        return end is { } to
            ? new Span(number, column - 1, endLine, to - lineStart, label.Text, primary)
            : new Span(number, column - 1, number, column, label.Text, primary);
    }

    // A line as it is shown, with tabs expanded, and the column of the character at an index in it.
    private static (string Text, int Column) Display(string line, int index)
    {
        var text = new StringBuilder();
        var (width, column) = (0, -1);
        var i = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (i >= index && column < 0) column = width;
            if (rune.Value == '\t')
            {
                var spaces = TabWidth - width % TabWidth;
                text.Append(' ', spaces);
                width += spaces;
            }
            else if (Rune.IsControl(rune))
            {
                text.Append(' ');
                width++;
            }
            else
            {
                text.Append(rune.ToString());
                width += WidthOf(rune);
            }

            i += rune.Utf16SequenceLength;
        }

        return (text.ToString(), column < 0 ? width + Math.Max(0, index - i) : column);
    }

    // As terminals show them: East Asian wide characters and emoji take two columns, combining marks none.
    private static int WidthOf(Rune rune)
    {
        if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.Format)
            return 0;
        return rune.Value is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3
            or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6
            or >= 0x1F300 and <= 0x1F64F or >= 0x1F900 and <= 0x1F9FF or >= 0x20000 and <= 0x3FFFD
            ? 2
            : 1;
    }

    // The columns of a long line that are shown: those around what is marked in it. Marks too far apart to be shown
    // together give way to the primary one.
    private static (int From, int To) Window(string line, IReadOnlyList<Span> marked)
    {
        var total = Display(line, line.Length).Column;
        if (total <= MaxWidth) return (0, total);
        if (marked.Count == 0) return (0, MaxWidth);

        var start = marked.Min(s => Display(line, s.Start).Column);
        var end = marked.Max(s => s.EndLine == s.Line ? Display(line, s.End).Column : Display(line, s.Start).Column + 1);
        if (end - start >= MaxWidth)
        {
            var first = marked.FirstOrDefault(s => s.Primary) ?? marked[0];
            (start, end) = (Display(line, first.Start).Column, 0);
        }

        // Some of what leads up to the first mark, or less if that would leave the last one out.
        var from = Math.Max(start - MaxWidth / 3, Math.Min(end + 1 - MaxWidth, start - 1));
        from = Math.Clamp(from, 0, total - MaxWidth);
        return (from, from + MaxWidth);
    }

    private static string Cut(string text, int from, int to)
    {
        var cut = new StringBuilder(from > 0 ? "…" : "");
        var column = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var width = WidthOf(rune);
            if (column >= from + (from > 0 ? 1 : 0) && column + width <= to) cut.Append(rune.ToString());
            column += width;
        }

        if (column > to) cut.Append('…');
        return cut.ToString();
    }

    private static string Short(string path)
    {
        if (!Path.IsPathRooted(path)) return path;
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), path);
        return relative.StartsWith("..", StringComparison.Ordinal) ? path : relative;
    }

    private sealed class Page(bool color)
    {
        private readonly StringBuilder _text = new();

        public void Line(string line)
        {
            if (_text.Length > 0) _text.Append('\n');
            _text.Append(line);
        }

        private string Paint(string code, string text) => color ? $"\u001b[{code}m{text}\u001b[0m" : text;
        public string Red(string text) => Paint("1;31", text);
        public string Blue(string text) => Paint("34", text);
        public string Bold(string text) => Paint("1", text);
        public string Mark(string text, bool primary) => primary ? Paint("31", text) : Blue(text);

        public override string ToString() => _text.ToString();
    }
}
