using System.Globalization;
using System.Text;

namespace Lispish;

/// <summary>A run of a diagnostic that is shown one way, such as its border or a bracket of its code.</summary>
public sealed record StyleSpan(int Start, int Length, string Class);

/// <summary>A diagnostic laid out, with what each part of it is, for it to be coloured by.</summary>
public sealed record StyledText(string Text, IReadOnlyList<StyleSpan> Spans);

/// <summary>
/// Lays out a diagnostic for a person to read: the title, the source with the place underlined, and what else it has to
/// say. Lines are separated by '\n', with none at the end.
/// </summary>
public static class DiagnosticRenderer
{
    private const int TabWidth = 4;
    private const int MaxWidth = 120; // of a line of source, in columns, before it is cut down
    private const int MaxSpan = 6;    // lines of one expression, before its middle is left out

    /// <summary>Whether errors written to the standard error stream should be coloured: to a terminal that wants it.</summary>
    public static bool ColorsStandardError => !OperatingSystem.IsBrowser() && !Console.IsErrorRedirected
        && string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("NO_COLOR"));

    /// <summary>Shows any exception; one of Lispish's own has its source.</summary>
    public static string Render(Exception error, bool color = false) =>
        color ? Ansi(Style(error)) : Style(error).Text;

    public static string Render(Diagnostic diagnostic, bool color = false) =>
        color ? Ansi(Style(diagnostic)) : Style(diagnostic).Text;

    /// <summary>The same text as <see cref="Render(Exception, bool)"/> gives without colour, and what its parts are.</summary>
    public static StyledText Style(Exception error) => Style(error switch
    {
        EvalException e => e.Diagnostic,
        ParseException e => e.Diagnostic,
        _ => new Diagnostic(error.Message)
    });

    public static StyledText Style(Diagnostic diagnostic)
    {
        var page = new Page();
        page.Line(new(diagnostic.IsWarning ? "warning" : "error", "label"), new($": {diagnostic.Title}", "title"));

        var labels = new List<(Label Label, bool Primary)>();
        if (diagnostic.Primary is { At.IsKnown: true } primary) labels.Add((primary, true));
        labels.AddRange(diagnostic.Secondary.Where(l => l.At.IsKnown).Select(l => (l, false)));
        // A library calls some functions, as a flow does, where there is no call of the program's to mark. The other
        // place that is known is marked as the fault, so that there is something to look at.
        if (diagnostic.Primary is { At.IsKnown: false, Text: { } said } && labels is [(var other, false)])
            labels[0] = (other with { Text = said }, true);
        // Those in the same source are shown together, the first of them with the primary one.
        foreach (var group in labels.GroupBy(l => SourceStore.Find(l.Label.At) ?? diagnostic.Source))
            Snippet(page, group.Key, [..group]);

        Paragraph(page, diagnostic.Text);
        Value(page, diagnostic.ExpectedIntro, diagnostic.Expected);
        Value(page, diagnostic.ActualIntro, diagnostic.Actual);
        Paragraph(page, diagnostic.Hint);
        Fixes(page, diagnostic);
        Value(page, "Called from:",
            diagnostic.Calls.Count == 0 ? null : string.Join('\n', diagnostic.Calls.Select(Describe)), "location");
        return page.ToStyledText();
    }

    // The lines as each fix would leave them. A hint introduces them all, so ones of a line each go together.
    private static void Fixes(Page page, Diagnostic diagnostic)
    {
        var together = new List<string>();
        foreach (var fix in diagnostic.Fixes)
        {
            var code = Corrected(fix, diagnostic);
            // What the hint already says is not said again.
            if (code is not null && diagnostic.Hint?.Contains(code, StringComparison.Ordinal) == true) continue;
            if (diagnostic.Hint is null) Value(page, fix.Title, code, code: true, orAlone: true);
            else if (code is not null) together.Add(code);
        }

        if (together.Count == 0) return;
        page.Line();
        foreach (var block in together.All(c => !c.Contains('\n')) ? [string.Join('\n', together)] : together.ToArray())
            Block(page, block, code: true);
    }

    // Null if there is no source to show it in, or it is too much to show.
    internal static string? Corrected(Fix fix, Diagnostic diagnostic)
    {
        if (fix.Edits.Count == 0) return null;
        var at = fix.Edits[0].At;
        if ((SourceStore.Find(at) ?? diagnostic.Source) is not { Text: var text }) return null;

        var offsets = fix.Edits.Select(e => (Edit: e, At: Lispish.Fix.OffsetOf(text, e.At))).OrderBy(e => e.At).ToList();
        if (offsets.Any(e => e.At is null || e.At + e.Edit.Length > text.Length)) return null;
        var changed = Lispish.Fix.Apply(text, fix.Edits);

        // The lines of the new text that the edits are in.
        var lines = new SortedSet<int>();
        var moved = 0;
        foreach (var (edit, offset) in offsets)
        {
            var from = offset!.Value + moved;
            var to = from + Math.Max(0, edit.Text.Length - 1);
            for (var line = LineOf(changed, from); line <= LineOf(changed, to); line++) lines.Add(line);
            moved += edit.Text.Length - edit.Length;
        }

        var all = changed.Split('\n');
        lines.RemoveWhere(n => n >= all.Length);
        if (lines.Count == 0) return null;

        // With the lines that an indented one is inside, it reads as part of something.
        var (first, last) = (lines.Min, lines.Max);
        var start = first;
        while (start > 0 && (all[start].Length == 0 || IndentOf(all[start]) > 0)) start--;
        if (last - start >= MaxSpan) start = first;
        var numbers = last - start < MaxSpan ? Enumerable.Range(start, last - start + 1) : lines;

        var shown = numbers.Select(n => all[n].TrimEnd('\r', ' ', '\t')).ToList();
        if (shown.Count > MaxSpan || shown.Any(l => l.Length > MaxWidth)) return null;
        var indent = shown.Where(l => l.Length > 0).Select(IndentOf).DefaultIfEmpty(0).Min();
        return string.Join('\n', shown.Select(l => l.Length > indent ? l[indent..] : "")).Replace("\t", "    ");

        static int IndentOf(string line) => line.Length - line.TrimStart(' ', '\t').Length;
        static int LineOf(string s, int index) => s.AsSpan(0, Math.Min(index, s.Length)).Count('\n');
    }

    private static string Ansi(StyledText shown)
    {
        var text = new StringBuilder();
        var done = 0;
        foreach (var span in shown.Spans)
        {
            text.Append(shown.Text, done, span.Start - done).Append("\u001b[").Append(CodeOf(span.Class)).Append('m')
                .Append(shown.Text, span.Start, span.Length).Append("\u001b[0m");
            done = span.Start + span.Length;
        }

        return text.Append(shown.Text, done, shown.Text.Length - done).ToString();
    }

    private static string CodeOf(string style) => style switch
    {
        "label" => "1;31",
        // Colours that code is not shown in, so that what is said about it is not taken for part of it.
        "primary" => "1;38;5;226",
        "primary-note" => "1;38;5;211",
        "secondary" => "1;97",
        "secondary-note" => "3;97",
        "title" => "1",
        "border" or "location" => "90",
        "variable" => "38;5;152",
        "head" => "94",
        "string" => "38;5;209",
        "comment" => "32",
        "unmatched" => "97;41",
        "bracket1" => "33",
        "bracket2" => "35",
        "bracket3" => "36",
        _ => "0"
    };

    private static string? ClassOf(Style style) => style switch
    {
        Lispish.Style.Plain => null,
        Lispish.Style.Text => "string",
        Lispish.Style.Name => "variable",
        _ => style.ToString().ToLowerInvariant()
    };

    // Neighbouring characters that are shown alike, as one part.
    private static IEnumerable<Part> Parts(IEnumerable<(string Text, string? Class)> characters)
    {
        var text = new StringBuilder();
        string? style = null;
        foreach (var character in characters)
        {
            if (character.Class != style && text.Length > 0)
            {
                yield return new Part(text.ToString(), style);
                text.Clear();
            }

            style = character.Class;
            text.Append(character.Text);
        }

        if (text.Length > 0) yield return new Part(text.ToString(), style);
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
        page.Line();
        page.Line(new Part(text));
    }

    // A block set off from the text. One that reads as code, rather than as words, is coloured as code is.
    private static void Value(
        Page page, string intro, string? value, string? style = null, bool? code = null, bool orAlone = false)
    {
        if (value is null && !orAlone) return;
        Paragraph(page, intro);
        if (value is null) return;
        page.Line();
        Block(page, value, style, code);
    }

    private static void Block(Page page, string value, string? style = null, bool? code = null)
    {
        value = value.ReplaceLineEndings("\n");
        code ??= style is null && value.Length > 0 && (value[0] is '(' or '[' or '\\' or '#' or '"' or ':' or '-' || char.IsAsciiDigit(value[0]));
        var styles = code.Value ? Highlighter.Classify(value, names: true) : null;
        var start = 0;
        foreach (var line in value.Split('\n'))
        {
            var from = start;
            page.Line([new("    "), ..styles is null
                ? [new Part(line, style)]
                : Parts(line.Select((c, i) => (c.ToString(), ClassOf(styles[from + i]))))]);
            start += line.Length + 1;
        }
    }

    // The lines an expression covers, from its first character to just after its last.
    private sealed record Span(int Line, int Start, int EndLine, int End, string? Text, bool Primary);

    private static void Snippet(Page page, SourceText? source, List<(Label Label, bool Primary)> labels)
    {
        var first = labels[0].Label.At;
        var name = source?.Name is { } path ? Short(path) : first.File is { } file ? Short(file) : null;
        var lines = source?.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToArray() ?? [];
        var spans = labels.Select(l => Locate(source, lines, l.Label, l.Primary)).OfType<Span>()
            .OrderBy(s => s.Line).ThenBy(s => s.Start).ToList();

        var width = spans.Count == 0 ? 1 : spans.Max(s => s.EndLine).ToString(CultureInfo.InvariantCulture).Length;
        var margin = new string(' ', width + 1);
        var place = name is not null ? $"{name}:{first.Line}:{first.Column}"
            : spans.Count > 0 ? $"input:{first.Line}:{first.Column}"
            : $"line {first.Line}, column {first.Column}";
        page.Line(new(margin), new("┌─", "border"), new(" "), new(place, "location"));
        if (spans.Count == 0) return;

        page.Line(new(margin), new("│", "border"));
        var styles = Highlighter.Classify(
            source!.Text, names: true, Evaluator.CoreForms, SourceReading.StartOf(source));
        var starts = new int[lines.Length];
        for (int i = 0, at = 0; i < lines.Length; i++)
        {
            starts[i] = at;
            var newline = source.Text.IndexOf('\n', at);
            at = newline + 1;
        }

        var bracketed = spans.Any(s => s.EndLine > s.Line);
        var shownTo = 0;

        // One for each line, so that its text and all the marks under it agree on where it starts.
        (int From, int To) WindowOf(int number) =>
            Window(lines[number - 1], [..spans.Where(s => s.Line == number)]);

        void Source(int number, Part bracket)
        {
            var (from, to) = WindowOf(number);
            var gutter = number.ToString(CultureInfo.InvariantCulture).PadLeft(width);
            page.Line([new($"{gutter} │", "border"), new(" "), bracket,
                ..Code(lines[number - 1], styles.AsSpan(starts[number - 1]), from, to)]);
            shownTo = number;
        }

        void Under(params Part[] parts) => page.Line([new(margin), new("│", "border"), new(" "), ..parts]);

        foreach (var span in spans)
        {
            if (shownTo > 0 && span.Line > shownTo + 1) page.Line(new(margin), new("⋮", "border"));
            var indent = new Part(bracketed ? "  " : "");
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
                Under([indent, new(new string(' ', start)), Mark(marks, span.Primary), ..Note(span)]);
                continue;
            }

            var count = span.EndLine - span.Line + 1;
            for (var number = span.Line; number <= span.EndLine; number++)
            {
                if (count > MaxSpan && number == span.Line + 3)
                {
                    page.Line(new(margin), new("⋮", "border"), new(" "), Mark("│", span.Primary));
                    number = span.EndLine - 2;
                    continue;
                }

                Source(number, Mark(number == span.Line ? "╭ " : "│ ", span.Primary));
            }

            var last = lines[span.EndLine - 1];
            var reach = Math.Clamp(Display(last, span.End).Column - WindowOf(span.EndLine).From - 1, 0, MaxWidth);
            Under([Mark($"╰─{new string('─', reach)}{(span.Primary ? '^' : '-')}", span.Primary), ..Note(span)]);
        }
    }

    private static Part Mark(string text, bool primary) => new(text, primary ? "primary" : "secondary");

    private static Part[] Note(Span span) =>
        span.Text is null ? [] : [new(" "), new(span.Text, span.Primary ? "primary-note" : "secondary-note")];

    // The end of an expression is not recorded, so the one at the position is read again to find it.
    private static Span? Locate(SourceText? source, string[] lines, Label label, bool primary)
    {
        var text = source?.Text;
        var (number, column) = (label.At.Line, label.At.Column);
        if (source is null || text is null || number > lines.Length || column > lines[number - 1].Length + 1) return null;

        // A mark of a given length is on the one line, even where it is just past the end of it.
        if (label.Length > 0)
            return new Span(number, column - 1, number, column - 1 + label.Length, label.Text, primary);

        var offset = column - 1;
        for (var i = 0; i < number - 1; i++)
        {
            var newline = text.IndexOf('\n', offset - (column - 1));
            offset = newline + 1 + column - 1;
        }

        var end = Parser.EndOfExpression(source, offset);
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
    internal static int WidthOf(Rune rune)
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

    // The columns of a line from one to another, coloured, with tabs expanded and an ellipsis for what is cut.
    private static IEnumerable<Part> Code(string line, ReadOnlySpan<Style> styles, int from, int to)
    {
        var shown = new List<(string, string?)>();
        if (from > 0) shown.Add(("…", null));
        var (column, i) = (0, 0);
        foreach (var rune in line.EnumerateRunes())
        {
            var style = ClassOf(styles[i]);
            i += rune.Utf16SequenceLength;
            var tab = rune.Value == '\t';
            var text = tab || Rune.IsControl(rune) ? " " : rune.ToString();
            var width = tab || Rune.IsControl(rune) ? 1 : WidthOf(rune);
            for (var n = tab ? TabWidth - column % TabWidth : 1; n > 0; n--)
            {
                if (column >= from + (from > 0 ? 1 : 0) && column + width <= to) shown.Add((text, style));
                column += width;
            }
        }

        if (column > to) shown.Add(("…", null));
        return Parts(shown);
    }

    private static string Short(string path)
    {
        if (!Path.IsPathRooted(path)) return path;
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), path);
        return relative.StartsWith("..", StringComparison.Ordinal) ? path : relative;
    }

    private readonly record struct Part(string Text, string? Class = null);

    private sealed class Page
    {
        private readonly StringBuilder _text = new();
        private readonly List<StyleSpan> _spans = [];

        // Spaces at the end of a line are left off.
        public void Line(params Part[] parts)
        {
            if (_text.Length > 0) _text.Append('\n');
            var start = _text.Length;
            foreach (var part in parts)
            {
                if (part.Class is not null && part.Text.Length > 0)
                    _spans.Add(new StyleSpan(_text.Length, part.Text.Length, part.Class));
                _text.Append(part.Text);
            }

            while (_text.Length > start && _text[^1] == ' ') _text.Length--;
            while (_spans.Count > 0 && _spans[^1].Start + _spans[^1].Length > _text.Length)
            {
                var last = _spans[^1];
                _spans.RemoveAt(_spans.Count - 1);
                if (last.Start < _text.Length) _spans.Add(last with { Length = _text.Length - last.Start });
            }
        }

        public StyledText ToStyledText() => new(_text.ToString(), _spans);
    }
}
