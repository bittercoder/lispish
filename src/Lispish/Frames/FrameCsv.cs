using System.Buffers;
using System.Text;

namespace Lispish;

/// <summary>
/// Reads separated values a record at a time from a reader, so that a file need not be held whole. A field is null where
/// it is empty and not quoted. A quote starts a quoted field only at its beginning.
/// </summary>
internal sealed class CsvReader(TextReader input, char separator, string function,
    int longest = CsvReader.DefaultLongestRecord)
{
    /// <summary>The most characters a record may have, unless :max-record says otherwise.</summary>
    public const int DefaultLongestRecord = 1_000_000;

    private readonly char[] _buffer = new char[1 << 16];
    private readonly SearchValues<char> _ends = SearchValues.Create([separator, '\r', '\n']);
    private readonly StringBuilder _field = new();
    private int _start, _length;
    private bool _begun;

    // The line that is being read, and the one that the last record started on, counting from 1.
    private int _line = 1;

    // The characters of the record that is being read, and the line a quoted field of it was last opened on.
    private long _size;
    private int _quote;

    public int Line { get; private set; }

    /// <summary>Whether the last record was an empty line.</summary>
    public bool IsBlank { get; private set; }

    /// <summary>
    /// The fields, by their place, whose text is not wanted: each is read past, and given as empty text or, where it was
    /// empty, as null.
    /// </summary>
    public bool[]? Skip { get; set; }

    /// <summary>Reads the fields of the next record into <paramref name="fields"/>, or returns false at the end.</summary>
    public bool Read(List<string?> fields)
    {
        fields.Clear();
        if (!_begun)
        {
            _begun = true;
            if (Fill() && _buffer[_start] == '\uFEFF') _start++;
        }

        if (!Fill()) return false;
        Line = _line;
        (_size, _quote) = (0, 0);
        var quotedAny = false;
        while (true)
        {
            var skip = Skip is { } skipped && fields.Count < skipped.Length && skipped[fields.Count];
            if (Fill() && _buffer[_start] == '"')
            {
                quotedAny = true;
                fields.Add(Quoted(skip));
            }
            else
            {
                fields.Add(Unquoted(skip));
            }

            if (!Fill()) break;
            var end = _buffer[_start++];
            if (end == separator)
            {
                Took(1);
                continue;
            }

            if (end == '\r' && Fill() && _buffer[_start] == '\n') _start++;
            _line++;
            break;
        }

        IsBlank = !quotedAny && fields is [null];
        return true;
    }

    // Counts what a record takes, so that a quote that is never closed does not have the whole of a large file read.
    private void Took(int characters, bool quoted = false)
    {
        if ((_size += characters) <= longest) return;
        var message = quoted
            ? $"{function}: line {_quote}: a quoted field is not closed within the {longest} characters a record may have"
            : $"{function}: line {Line}: a record is longer than {longest} characters";
        throw EvalException.About(message,
            new CallFault(Spot.Arg(0), "Record too long",
                quoted ? $"a quote opened on line {_quote} is never closed, or closes too far on"
                    : $"line {Line} of the data is too long")
            {
                Hint = (quoted ? "Close the field with a quote. " : "")
                    + "If the record is meant to be that long, give a larger :max-record."
            });
    }

    // Whether there is anything left, reading more into the buffer where it is used up.
    private bool Fill()
    {
        if (_start < _length) return true;
        _start = 0;
        _length = input.Read(_buffer, 0, _buffer.Length);
        return _length > 0;
    }

    private string? Unquoted(bool skip)
    {
        _field.Clear();
        while (Fill())
        {
            var rest = _buffer.AsSpan(_start, _length - _start);
            var end = rest.IndexOfAny(_ends);
            Took(end >= 0 ? end : rest.Length);
            if (end >= 0)
            {
                _start += end;
                if (skip) return end == 0 && _field.Length == 0 ? null : "";
                if (_field.Length == 0) return end == 0 ? null : new string(rest[..end]);
                _field.Append(rest[..end]);
                break;
            }

            _field.Append(rest);
            _start = _length;
        }

        return _field.Length == 0 ? null : skip ? "" : _field.ToString();
    }

    private string? Quoted(bool skip)
    {
        var opened = _quote = _line;
        _start++;
        _field.Clear();
        while (true)
        {
            if (!Fill())
                throw EvalException.About($"{function}: line {opened}: a quoted field is never closed",
                    new CallFault(Spot.Arg(0), "Unclosed quote", $"a quote opened on line {opened} is never closed")
                    {
                        Hint = "Close the field with a quote. A quote inside a quoted field is written twice (\"\")."
                    });
            var rest = _buffer.AsSpan(_start, _length - _start);
            var quote = rest.IndexOf('"');
            var text = quote < 0 ? rest : rest[..quote];
            Took(text.Length, true);
            _field.Append(text);
            _line += text.Count('\n');
            if (quote < 0)
            {
                _start = _length;
                continue;
            }

            _start += quote + 1;
            if (Fill() && _buffer[_start] == '"')
            {
                _field.Append('"');
                _start++;
                continue;
            }

            if (Fill() && !_ends.Contains(_buffer[_start]))
            {
                var after = new StringValue(_buffer[_start].ToString()).ToSyntax();
                throw EvalException.About($"{function}: line {_line}: a quoted field has {after} after its closing quote",
                    new CallFault(Spot.Arg(0), "Text after a closing quote", $"line {_line} has {after} after a closing quote")
                    {
                        Hint = "Write a quote inside a quoted field twice (\"\"), or put the separator after the closing quote."
                    });
            }
            return skip ? "" : _field.ToString();
        }
    }
}

/// <summary>Reading a whole frame from separated values, and writing one as them.</summary>
internal static class FrameCsv
{
    /// <summary>The names of the columns, from the first line, and only that much is read.</summary>
    public static IReadOnlyList<string> Header(TextReader input, char separator, string function, int longest) =>
        Header(new CsvReader(input, separator, function, longest));

    private static List<string> Header(CsvReader reader)
    {
        var fields = new List<string?>();
        do
        {
            if (!reader.Read(fields)) return [];
        } while (reader.IsBlank);

        return FrameText.Names(fields);
    }

    /// <summary>
    /// A frame of the text, or of those of its columns that are wanted, and of those that are given a type, whose every
    /// cell has to be of it.
    /// </summary>
    public static FrameValue Parse(TextReader input, char separator, FrameReading reading,
        IReadOnlySet<string>? wanted = null)
    {
        var reader = new CsvReader(input, separator, reading.Function, reading.LongestRecord);
        var all = Header(reader);
        if (all.Count == 0) return FrameText.Frame(reading, [], [], 0, _ => "");

        var fields = new List<string?>();
        var kept = Kept(all, reading, wanted);
        var names = kept.Select(i => all[i]).ToArray();
        Skipping(reader, all.Count, kept);

        var columns = names.Select(_ => new List<string?>()).ToArray();
        var lines = new List<int>();
        while (NextRow(reader, fields, all.Count, reading))
        {
            for (var i = 0; i < kept.Length; i++) columns[i].Add(fields[kept[i]]);
            lines.Add(reader.Line);
        }

        FrameText.RequireColumns(reading, all);
        return FrameText.Frame(reading, names, columns, lines.Count, row => $"line {lines[row]}");
    }

    // The places of the columns to be read: those that are wanted, and those that are given a type.
    private static int[] Kept(IReadOnlyList<string> all, FrameReading reading, IReadOnlySet<string>? wanted) =>
        Enumerable.Range(0, all.Count)
            .Where(i => wanted is null || wanted.Contains(all[i]) || reading.Types.ContainsKey(all[i])).ToArray();

    private static void Skipping(CsvReader reader, int width, int[] kept)
    {
        // With one column an empty line is a row, which is told by its field, so that is never passed over.
        if (kept.Length == width || width == 1) return;
        var skip = new bool[width];
        Array.Fill(skip, true);
        foreach (var i in kept) skip[i] = false;
        reader.Skip = skip;
    }

    // Reads the next row that is to be kept, with a field for each column.
    private static bool NextRow(CsvReader reader, List<string?> fields, int width, FrameReading reading)
    {
        while (reader.Read(fields))
        {
            // Where there is one column, an empty line is a row in which it is missing.
            if (width > 1 && reader.IsBlank) continue;
            if (fields.Count == width) return true;
            switch (fields.Count < width ? reading.ShortRows : reading.LongRows)
            {
                case RaggedRows.Skip:
                    continue;
                case RaggedRows.Fill:
                    while (fields.Count < width) fields.Add(null);
                    return true;
                case RaggedRows.Truncate:
                    fields.RemoveRange(width, fields.Count - width);
                    return true;
                default:
                    throw Ragged(reading.Function, reader.Line, fields.Count, width);
            }
        }

        return false;
    }

    private static EvalException Ragged(string function, int line, int found, int width)
    {
        var count = Suggest.Plural(found, "field");
        var isShort = found < width;
        var option = isShort ? "short-rows" : "long-rows";
        var repair = isShort ? "fill" : "truncate";
        return EvalException.About($"{function}: line {line} has {count}, but the header has {width}",
            new CallFault(Spot.Arg(0), "Rows of different lengths", $"line {line} of the data has {count}")
            {
                Hint = isShort
                    ? $"Add {(width - found == 1 ? "a field" : $"{width - found} fields")} to line {line}, left empty where there is no value. Or add :{option} :{repair} to read what is missing as nil, or :{option} :skip to leave such rows out."
                    : $"Take the extra fields off line {line}, or name them in the header. A field with a separator in it goes in quotes. Or add :{option} :{repair} to drop the extra values, or :{option} :skip to leave such rows out.",
                Fixes = call =>
                [
                    .. new[]
                    {
                        FixEdits.Option(call, function, option, repair,
                            isShort ? "Read missing values as nil" : "Drop the extra values"),
                        FixEdits.Option(call, function, option, "skip", "Leave such rows out")
                    }.OfType<Fix>()
                ]
            });
    }

    /// <summary>
    /// The rows of a file a batch at a time, each with the lines its rows start on, typed as <see cref="Parse"/> types
    /// them. Where a type has to be inferred, or a column is of dates, the file is read through once first to find it,
    /// which needs a file that can be read again. There is at least one batch, of no rows where the file has none.
    /// </summary>
    public static IEnumerable<(FrameValue Frame, int[] Lines)> Batches(Stream file, char separator, FrameReading reading,
        IReadOnlySet<string>? wanted, int size)
    {
        var fields = new List<string?>();
        (CsvReader Reader, List<string> Names, int[] Kept) Open()
        {
            var input = new StreamReader(file, leaveOpen: true);
            var reader = new CsvReader(input, separator, reading.Function, reading.LongestRecord);
            var all = Header(reader);
            var kept = Kept(all, reading, wanted);
            Skipping(reader, all.Count, kept);
            return (reader, all, kept);
        }

        var (reader, all, kept) = Open();
        if (all.Count == 0)
        {
            yield return (FrameText.Frame(reading, [], [], 0, _ => ""), []);
            yield break;
        }

        FrameText.RequireColumns(reading, all);
        var names = kept.Select(i => all[i]).ToArray();
        var surveys = names.Select(n => new ColumnSurvey(reading.Types.TryGetValue(n, out var type) ? type
            : reading.Infer ? null : FrameType.String)).ToArray();
        if (surveys.Any(s => s.NeedsCells))
        {
            while (NextRow(reader, fields, all.Count, reading))
                for (var i = 0; i < kept.Length; i++) surveys[i].Add(fields[kept[i]]);
            file.Position = 0;
            (reader, all, kept) = Open();
        }

        var lines = new List<int>();
        var first = true;
        while (true)
        {
            var builders = names.Select((name, i) => surveys[i].NewBuilder(name)).ToArray();
            lines.Clear();
            while (lines.Count < size && NextRow(reader, fields, all.Count, reading))
            {
                for (var i = 0; i < kept.Length; i++)
                    if (!builders[i].Add(fields[kept[i]]))
                        throw FrameText.Wrong(reading, surveys[i].Type, names[i], fields[kept[i]]!, $"line {reader.Line}");
                lines.Add(reader.Line);
            }

            if (lines.Count == 0 && !first) yield break;
            first = false;
            yield return (new FrameValue([.. builders.Select(b => b.Build())], lines.Count), [.. lines]);
            if (lines.Count < size) yield break;
        }
    }

    public static void Write(FrameValue frame, TextWriter output, char separator)
    {
        if (frame.Width == 0) return;
        var writer = new CsvWriter(output, separator);
        writer.Record(frame.Columns.Select(c => c.Name));
        WriteRows(frame, writer);
    }

    public static void WriteRows(FrameValue frame, CsvWriter writer)
    {
        for (var row = 0; row < frame.Height; row++)
        {
            for (var i = 0; i < frame.Width; i++) writer.Field(i, FrameText.Write(frame.Columns[i][row]));
            writer.End();
        }
    }
}

/// <summary>Writes separated values, a field at a time.</summary>
internal sealed class CsvWriter(TextWriter output, char separator)
{
    private readonly SearchValues<char> _quoted = SearchValues.Create([separator, '"', '\r', '\n']);

    public void Record(IEnumerable<string?> fields)
    {
        var i = 0;
        foreach (var field in fields) Field(i++, field);
        End();
    }

    public void End() => output.Write('\n');

    /// <summary>Writes the field at a place in its record, where null is a missing value.</summary>
    public void Field(int i, string? text)
    {
        if (i > 0) output.Write(separator);
        if (text is null) return;
        // Empty text is quoted, to tell it from a missing value, as is a space at an end that might be trimmed.
        if (text.Length == 0 || text.AsSpan().ContainsAny(_quoted) || text[0] is ' ' or '\uFEFF' || text[^1] == ' ')
        {
            output.Write('"');
            output.Write(text.Replace("\"", "\"\""));
            output.Write('"');
        }
        else
        {
            output.Write(text);
        }
    }
}
