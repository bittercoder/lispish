using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Lispish;

/// <summary>A frame as it is shown: ruled columns of text, and the JSON of the table that a page draws.</summary>
internal static class FrameDisplay
{
    public const int DefaultLimit = 50;

    // The widest that a cell is in the ruled text. A page shows the whole of it.
    private const int WidestCell = 40;

    // The largest integer that JavaScript's numbers hold exactly.
    private const long WidestInteger = 9007199254740991;

    /// <summary>The ruled text of the first rows, with each column's type, and the shape of the whole frame.</summary>
    public static string Text(FrameValue frame, int limit, string? note = null)
    {
        var shown = frame.Head(limit);
        var text = new StringBuilder();
        if (frame.Width > 0)
        {
            var columns = shown.Columns.Select(column =>
            {
                var cells = new string[shown.Height + 2];
                cells[0] = Fit(column.Name);
                cells[1] = column.Type.Name();
                for (var row = 0; row < shown.Height; row++) cells[row + 2] = Fit(CellText(column[row]));
                var right = column.Type.IsNumeric();
                return (Cells: cells, Width: cells.Max(WidthOf), Right: right);
            }).ToList();

            void Rule(char left, char between, char end)
            {
                text.Append(left);
                for (var i = 0; i < columns.Count; i++)
                {
                    if (i > 0) text.Append(between);
                    text.Append('─', columns[i].Width + 2);
                }

                text.Append(end).Append('\n');
            }

            void Line(int line)
            {
                text.Append('│');
                foreach (var (cells, width, right) in columns)
                {
                    var padding = width - WidthOf(cells[line]);
                    text.Append(' ').Append(' ', right ? padding : 0).Append(cells[line]).Append(' ', right ? 0 : padding)
                        .Append(" │");
                }

                text.Append('\n');
            }

            Rule('┌', '┬', '┐');
            Line(0);
            Line(1);
            Rule('├', '┼', '┤');
            for (var row = 0; row < shown.Height; row++) Line(row + 2);
            Rule('└', '┴', '┘');
        }

        var rows = Counted(frame.Height, "row");
        if (shown.Height < frame.Height) rows = $"showing {Number(shown.Height)} of {rows}";
        text.Append(rows).Append(", ").Append(Counted(frame.Width, "column"));
        if (note is not null) text.Append(", ").Append(note);
        return text.ToString();
    }

    /// <summary>
    /// The first rows as {"columns", "types", "rows", "total"}, where total is the number of rows of the whole frame, and
    /// "note" is more to say after the number of rows, if there is any. A cell
    /// is a number or boolean where JSON holds it exactly and writes it the same, null where it is missing, and otherwise
    /// its text.
    /// </summary>
    public static string Table(FrameValue frame, int limit, string? note = null)
    {
        var shown = frame.Head(limit);
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteStartArray("columns");
            foreach (var column in shown.Columns) json.WriteStringValue(column.Name);
            json.WriteEndArray();
            json.WriteStartArray("types");
            foreach (var column in shown.Columns) json.WriteStringValue(column.Type.Name());
            json.WriteEndArray();
            json.WriteStartArray("rows");
            for (var row = 0; row < shown.Height; row++)
            {
                json.WriteStartArray();
                foreach (var column in shown.Columns) WriteCell(json, column.Type, column[row]);
                json.WriteEndArray();
            }

            json.WriteEndArray();
            json.WriteNumber("total", frame.Height);
            if (note is not null) json.WriteString("note", note);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteCell(Utf8JsonWriter json, FrameType type, SExprBase value)
    {
        switch (value)
        {
            case NilValue: json.WriteNullValue(); break;
            case IntValue i when type == FrameType.Int && Math.Abs((decimal)i.Value) <= WidestInteger:
                json.WriteNumberValue(i.Value);
                break;
            // 2.0 would be read, and shown, as 2.
            case DoubleValue d when type == FrameType.Double && double.IsFinite(d.Value) && !d.ToSyntax().EndsWith(".0"):
                json.WriteNumberValue(d.Value);
                break;
            case BooleanValue b when type == FrameType.Bool: json.WriteBooleanValue(b.Value); break;
            default: json.WriteStringValue(CellText(value)); break;
        }
    }

    // As a file is written, but for a time, and for what only a file writes apart from Lispish's own way.
    internal static string CellText(SExprBase value) => value switch
    {
        StringValue or DecimalValue or DotNetObject { Value: DateOnly } => FrameText.Write(value)!,
        DotNetObject { Value: DateTime time } => time.ToString(
            time.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        _ => value.ToSyntax()
    };

    // On one line, and no wider than the widest cell.
    private static string Fit(string cell)
    {
        // Most cells are short and plain, and are shown as they are.
        if (cell.Length <= WidestCell && !cell.AsSpan().ContainsAnyExceptInRange(' ', '~')) return cell;

        var text = new StringBuilder();
        var width = 0;
        var fits = 0; // the length of what leaves room for the ellipsis
        Span<char> units = stackalloc char[2];
        foreach (var rune in cell.EnumerateRunes())
        {
            var before = text.Length;
            if (!Rune.IsControl(rune)) text.Append(units[..rune.EncodeToUtf16(units)]);
            else if (rune.Value == '\n') text.Append("\\n");
            else if (rune.Value == '\r') text.Append("\\r");
            else if (rune.Value == '\t') text.Append("\\t");
            else text.Append("\\u").Append(rune.Value.ToString("x4", CultureInfo.InvariantCulture));

            // What is escaped is plain, so is as wide as it is long.
            width += Rune.IsControl(rune) ? text.Length - before : DiagnosticRenderer.WidthOf(rune);
            if (width > WidestCell) return text.ToString(0, fits) + "…";
            if (width < WidestCell) fits = text.Length;
        }

        return text.ToString();
    }

    private static int WidthOf(string text)
    {
        var width = 0;
        foreach (var rune in text.EnumerateRunes()) width += DiagnosticRenderer.WidthOf(rune);
        return width;
    }

    private static string Number(int count) => count.ToString("N0", CultureInfo.InvariantCulture);

    private static string Counted(int count, string word) => $"{Number(count)} {word}{(count == 1 ? "" : "s")}";
}
