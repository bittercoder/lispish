using System.Text;

namespace Lispish;

/// <summary>Reading a frame from a pipe table in Markdown, and writing one as it.</summary>
internal static class FrameMarkdown
{
    public static FrameValue Parse(string text, int table, FrameReading reading)
    {
        var lines = new List<string>();
        using (var input = new StringReader(text))
            while (input.ReadLine() is { } line)
                lines.Add(line);

        var found = 0;
        string? fence = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].AsSpan().TrimStart();
            if (fence is not null)
            {
                if (trimmed.StartsWith(fence)) fence = null;
            }
            else if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                fence = trimmed[..3].ToString();
            }
            else if (i + 1 < lines.Count && lines[i].Contains('|') && IsRule(lines[i + 1], out var width)
                     && Cells(lines[i]) is var header && header.Count == width)
            {
                if (found++ == table) return Table(reading, header, lines, i + 2);
                // Past the whole of a table that was not asked for.
                for (i += 1; i + 1 < lines.Count && lines[i + 1].Contains('|'); i++) { }
            }
        }

        if (found == 0)
            throw EvalException.About($"{reading.Function}: there is no table",
                new CallFault(Spot.Arg(0), "No table", "there is no table in this")
                {
                    Hint = "A table is a line of names, then a line such as |---|---|, then the rows."
                });
        var has = found == 1 ? "is 1 table" : $"are {found} tables";
        throw EvalException.About($"{reading.Function}: there {has}, so there is no table {table}",
            new CallFault(Spot.Named("table"), "No such table", $"there is no table {table}")
            {
                Hint = found == 1 ? "Give :table 0, or leave it out." : $"Give :table a number from 0 to {found - 1}."
            });
    }

    // The rows that follow a header and its rule, up to a line without a pipe.
    private static FrameValue Table(FrameReading reading, List<string?> header, List<string> lines, int first)
    {
        var names = FrameText.Names(header);
        var columns = names.Select(_ => new List<string?>()).ToArray();
        var row = first;
        for (; row < lines.Count && lines[row].Contains('|'); row++)
        {
            var cells = Cells(lines[row]);
            if (cells.Count > names.Count)
                throw EvalException.About(
                    $"{reading.Function}: line {row + 1} has {cells.Count} cells, but the header has {names.Count}",
                    new CallFault(Spot.Arg(0), "Rows of different lengths", $"line {row + 1} of the data has {cells.Count} cells")
                    {
                        Hint = $"Take the extra cells off line {row + 1}, or add their names to the header. A pipe in a cell is written \\|."
                    });
            for (var i = 0; i < columns.Length; i++) columns[i].Add(i < cells.Count ? cells[i] : null);
        }

        return FrameText.Frame(reading, names, columns, row - first, r => $"line {first + r + 1}");
    }

    // The line under a header, such as |---|--:|, and how many columns it rules.
    private static bool IsRule(string line, out int width)
    {
        width = 0;
        if (!line.Contains('|')) return false;
        foreach (var cell in Cells(line))
        {
            var dashes = cell.AsSpan();
            if (dashes.StartsWith(":")) dashes = dashes[1..];
            if (dashes.EndsWith(":")) dashes = dashes[..^1];
            if (dashes.IsEmpty || dashes.ContainsAnyExcept('-')) return false;
            width++;
        }

        return width > 0;
    }

    // The cells of a row, split at pipes that are not escaped, or null where a cell is empty. \| \\ and \< stand for the
    // second character, and <br> for the end of a line.
    private static List<string?> Cells(string line)
    {
        var text = line.AsSpan().Trim();
        if (text.StartsWith("|")) text = text[1..];
        var cells = new List<string?>();
        var cell = new StringBuilder();
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] != '|')
            {
                if (text[i] == '\\') i = Math.Min(i + 1, text.Length - 1);
                continue;
            }

            // What follows the last pipe is a cell only if there is something there.
            if (i == text.Length && start == i && cells.Count > 0) break;
            cells.Add(Unescape(text[start..i].Trim(), cell));
            start = i + 1;
        }

        return cells;
    }

    private static string? Unescape(ReadOnlySpan<char> text, StringBuilder cell)
    {
        cell.Clear();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] is '\\' or '|' or '<')
            {
                cell.Append(text[++i]);
            }
            else if (text[i] == '<' && Break(text[i..]) is var length and > 0)
            {
                cell.Append('\n');
                i += length - 1;
            }
            else
            {
                cell.Append(text[i]);
            }
        }

        return cell.Length == 0 ? null : cell.ToString();
    }

    private static int Break(ReadOnlySpan<char> text)
    {
        foreach (var written in (ReadOnlySpan<string>)["<br>", "<br/>", "<br />"])
            if (text.StartsWith(written, StringComparison.OrdinalIgnoreCase))
                return written.Length;
        return 0;
    }

    public static void Write(FrameValue frame, TextWriter output)
    {
        if (frame.Width == 0) return;
        Line(i => Escape(frame.Columns[i].Name));
        Line(i => frame.Columns[i].Type is FrameType.Int or FrameType.Double or FrameType.Decimal ? "---:" : "---");
        for (var row = 0; row < frame.Height; row++)
            Line(i => Escape(FrameText.Write(frame.Columns[i][row]) ?? ""));

        void Line(Func<int, string> cell)
        {
            output.Write('|');
            for (var i = 0; i < frame.Width; i++)
            {
                output.Write(' ');
                output.Write(cell(i));
                output.Write(" |");
            }

            output.Write('\n');
        }
    }

    private static string Escape(string text) => text
        .Replace("\\", "\\\\").Replace("|", "\\|").Replace("<", "\\<")
        .Replace("\r\n", "<br>").Replace("\n", "<br>").Replace("\r", "<br>");
}
