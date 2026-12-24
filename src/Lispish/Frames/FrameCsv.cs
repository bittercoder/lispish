using System.Buffers;
using System.Text;

namespace Lispish;

/// <summary>
/// Reads separated values a record at a time from a reader, so that a file need not be held whole. A field is null where
/// it is empty and not quoted. A quote starts a quoted field only at its beginning.
/// </summary>
internal sealed class CsvReader(TextReader input, char separator, string function)
{
    private readonly char[] _buffer = new char[1 << 16];
    private readonly SearchValues<char> _ends = SearchValues.Create([separator, '\r', '\n']);
    private readonly StringBuilder _field = new();
    private int _start, _length;
    private bool _begun;

    // The line that is being read, and the one that the last record started on, counting from 1.
    private int _line = 1;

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
            if (end == separator) continue;
            if (end == '\r' && Fill() && _buffer[_start] == '\n') _start++;
            _line++;
            break;
        }

        IsBlank = !quotedAny && fields is [null];
        return true;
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
        var opened = _line;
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
    public static IReadOnlyList<string> Header(TextReader input, char separator, string function) =>
        Header(new CsvReader(input, separator, function));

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
        var reader = new CsvReader(input, separator, reading.Function);
        var all = Header(reader);
        if (all.Count == 0) return FrameText.Frame(reading, [], [], 0, _ => "");

        var fields = new List<string?>();
        var kept = Enumerable.Range(0, all.Count)
            .Where(i => wanted is null || wanted.Contains(all[i]) || reading.Types.ContainsKey(all[i])).ToArray();
        var names = kept.Select(i => all[i]).ToArray();
        // With one column an empty line is a row, which is told by its field, so that is never passed over.
        if (kept.Length < all.Count && all.Count > 1)
        {
            var skip = new bool[all.Count];
            Array.Fill(skip, true);
            foreach (var i in kept) skip[i] = false;
            reader.Skip = skip;
        }

        var columns = names.Select(_ => new List<string?>()).ToArray();
        var lines = new List<int>();
        while (reader.Read(fields))
        {
            // Where there is one column, an empty line is a row in which it is missing.
            if (all.Count > 1 && reader.IsBlank) continue;
            if (fields.Count != all.Count)
            {
                var count = Suggest.Plural(fields.Count, "field");
                throw EvalException.About(
                    $"{reading.Function}: line {reader.Line} has {count}, but the header has {all.Count}",
                    new CallFault(Spot.Arg(0), "Rows of different lengths", $"line {reader.Line} of the data has {count}")
                    {
                        Hint = fields.Count < all.Count
                            ? $"Add {(all.Count - fields.Count == 1 ? "a field" : $"{all.Count - fields.Count} fields")} to line {reader.Line}, left empty where there is no value."
                            : $"Take the extra fields off line {reader.Line}, or name them in the header. A field with a separator in it goes in quotes."
                    });
            }
            for (var i = 0; i < kept.Length; i++) columns[i].Add(fields[kept[i]]);
            lines.Add(reader.Line);
        }

        FrameText.RequireColumns(reading, all);
        return FrameText.Frame(reading, names, columns, lines.Count, row => $"line {lines[row]}");
    }

    public static void Write(FrameValue frame, TextWriter output, char separator)
    {
        if (frame.Width == 0) return;
        var quoted = SearchValues.Create([separator, '"', '\r', '\n']);
        for (var i = 0; i < frame.Width; i++) Field(i, frame.Columns[i].Name);
        output.Write('\n');
        for (var row = 0; row < frame.Height; row++)
        {
            for (var i = 0; i < frame.Width; i++) Field(i, FrameText.Write(frame.Columns[i][row]));
            output.Write('\n');
        }

        void Field(int i, string? text)
        {
            if (i > 0) output.Write(separator);
            if (text is null) return;
            // Empty text is quoted, to tell it from a missing value, as is a space at an end that might be trimmed.
            if (text.Length == 0 || text.AsSpan().ContainsAny(quoted) || text[0] is ' ' or '\uFEFF' || text[^1] == ' ')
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
}
