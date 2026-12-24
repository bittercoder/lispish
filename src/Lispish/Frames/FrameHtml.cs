namespace Lispish;

/// <summary>Reading a frame from a table in HTML, and writing one as it.</summary>
internal static class FrameHtml
{
    // Spans can ask for far more cells than the text has, so a table stops being read where it has this many.
    private const int MostCells = 10_000_000;

    /// <summary>The table with a number, counting from 0, or with an id or a caption.</summary>
    public static FrameValue Parse(string html, SExprBase which, FrameReading reading)
    {
        var tables = HtmlTables.Find(html);
        var function = reading.Function;
        if (tables.Count == 0)
            throw EvalException.About($"{function}: there is no <table>",
                new CallFault(Spot.Arg(0), "No table", "there is no <table> in this")
                {
                    Hint = "Give HTML that has a <table> element."
                });
        var has = tables.Count == 1 ? "is 1 table" : $"are {tables.Count} tables";
        var range = tables.Count == 1 ? "Give :table 0, or leave it out." : $"Give :table a number from 0 to {tables.Count - 1}.";
        var table = which switch
        {
            IntValue { Value: >= 0 } number => number.Value < tables.Count
                ? tables[(int)number.Value]
                : throw EvalException.About($"{function}: there {has}, so there is no table {number.Value}",
                    new CallFault(Spot.Named("table"), "No such table", $"there is no table {number.Value}") { Hint = range }),
            StringValue name => tables.FirstOrDefault(t => t.Id == name.Value || t.Caption == name.Value)
                ?? throw EvalException.About($"{function}: no table has the id or caption {name.ToSyntax()}",
                    new CallFault(Spot.Named("table"), "No such table", "no table is called this")
                    {
                        Hint = Named(tables, name.Value)
                    }),
            _ => throw EvalException.About(
                $"{function}: :table is the number of a table, counting from 0, or its id or caption, but was given {Blame.Shown(which)}",
                new CallFault(Spot.Named("table"), "Bad table number", $"this is {Blame.Describe(which)}")
                {
                    Hint = "Give :table 0 for the first table, or its id or caption as a string."
                })
        };
        return Read(table, reading);
    }

    private static string Named(IReadOnlyList<HtmlTables.Table> tables, string name)
    {
        var names = tables.SelectMany(t => new[] { t.Id, t.Caption }).OfType<string>().Where(n => n.Length > 0).ToList();
        return Suggest.Similar(name, names) is { Count: > 0 } near
            ? $"Did you mean {Suggest.Join([.. near.Select(n => new StringValue(n).ToSyntax())], "or")}?"
            : names.Count > 0
                ? $"The tables are called {Suggest.Join([.. names.Select(n => new StringValue(n).ToSyntax())])}."
                : "No table here has an id or a caption, so give its number, such as :table 0.";
    }

    private sealed record Line(List<string?> Cells, bool IsHeader, bool InHead, int Number);

    private static FrameValue Read(HtmlTables.Table table, FrameReading reading)
    {
        var lines = Grid(table, reading.Function, out var width);

        // The header is the rows of thead, or else the rows of th that the table starts with, or else its first row.
        var head = lines.Where(l => l.InHead).ToList();
        var body = lines.Where(l => !l.InHead).ToList();
        if (head.Count == 0 && body.Count > 0)
        {
            var headers = body.TakeWhile(l => l.IsHeader).Count();
            if (headers == 0 || headers == body.Count) headers = 1;
            head = body.GetRange(0, headers);
            body.RemoveRange(0, headers);
        }

        // A column under more than one heading is named by all of them.
        var names = FrameText.Names(Enumerable.Range(0, width).Select(column =>
        {
            var parts = new List<string>();
            foreach (var line in head)
                if (column < line.Cells.Count && line.Cells[column] is { } text && (parts.Count == 0 || parts[^1] != text))
                    parts.Add(text);
            return string.Join(' ', parts);
        }));

        var columns = names.Select((_, column) => body.Select(l => column < l.Cells.Count ? l.Cells[column] : null).ToList()).ToArray();
        return FrameText.Frame(reading, names, columns, body.Count, row => $"line {body[row].Number}");
    }

    // The rows of a table as a page lays them out, but with a cell that spans others repeated in each of them.
    private static List<Line> Grid(HtmlTables.Table table, string function, out int width)
    {
        var lines = new List<Line>();
        // For each column, how many more rows the cell above it covers.
        var spans = new List<(int Left, string? Text, bool IsHeader)>();
        var total = 0L;
        var group = 0;
        var widest = 0;
        foreach (var row in table.Rows)
        {
            // A total at the foot of a table is not one of its rows.
            if (row.Section == HtmlTables.Section.Foot) continue;
            if (row.Group != group) spans.Clear();
            group = row.Group;

            var cells = new List<string?>();
            var isHeader = true;
            var column = 0;
            foreach (var cell in row.Cells)
            {
                while (column < spans.Count && spans[column].Left > 0) Covered(column++);
                var text = cell.Text.Length == 0 ? null : cell.Text;
                for (var i = 0; i < cell.Columns; i++, column++)
                {
                    Put(column, text, cell.IsHeader);
                    while (spans.Count <= column) spans.Add(default);
                    spans[column] = (cell.Rows - 1, text, cell.IsHeader);
                }
            }

            for (; column < spans.Count; column++)
                if (spans[column].Left > 0)
                    Covered(column);
            while (spans is [.., { Left: 0 }]) spans.RemoveAt(spans.Count - 1);

            if (cells.Count == 0) continue;
            total += cells.Count;
            widest = Math.Max(widest, cells.Count);
            lines.Add(new Line(cells, isHeader, row.Section == HtmlTables.Section.Head, row.Line));

            void Covered(int at)
            {
                var span = spans[at];
                Put(at, span.Text, span.IsHeader);
                spans[at] = span with { Left = span.Left - 1 };
            }

            void Put(int at, string? text, bool header)
            {
                if (total + at >= MostCells || (long)(lines.Count + 1) * Math.Max(at + 1, widest) > MostCells)
                    throw EvalException.About(
                        $"{function}: the table is too large, at more than {MostCells:N0} cells",
                        new CallFault(Spot.Arg(0), "Table too large", "this table has too many cells")
                        {
                            Hint = "Check its rowspan and colspan, or cut the table into smaller ones."
                        });
                while (cells.Count <= at) cells.Add(null);
                cells[at] = text;
                isHeader &= header;
            }
        }

        width = widest;
        return lines;
    }

    public static void Write(FrameValue frame, TextWriter output)
    {
        output.Write("<table>\n<thead>\n");
        Row("th", i => frame.Columns[i].Name);
        output.Write("</thead>\n<tbody>\n");
        for (var row = 0; row < frame.Height; row++)
            Row("td", i => FrameText.Write(frame.Columns[i][row]) ?? "");
        output.Write("</tbody>\n</table>\n");

        void Row(string tag, Func<int, string> text)
        {
            output.Write("<tr>");
            for (var i = 0; i < frame.Width; i++)
                output.Write($"<{tag}>{Escape(text(i))}</{tag}>");
            output.Write("</tr>\n");
        }
    }

    private static string Escape(string text) => text
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;")
        .Replace("\r\n", "<br>").Replace("\n", "<br>").Replace("\r", "<br>");
}
