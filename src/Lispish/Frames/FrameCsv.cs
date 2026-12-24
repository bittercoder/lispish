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
            if (Fill() && _buffer[_start] == '"')
            {
                quotedAny = true;
                fields.Add(Quoted());
            }
            else
            {
                fields.Add(Unquoted());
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

    private string? Unquoted()
    {
        _field.Clear();
        while (Fill())
        {
            var rest = _buffer.AsSpan(_start, _length - _start);
            var end = rest.IndexOfAny(_ends);
            if (end >= 0)
            {
                _start += end;
                if (_field.Length == 0) return end == 0 ? null : new string(rest[..end]);
                _field.Append(rest[..end]);
                break;
            }

            _field.Append(rest);
            _start = _length;
        }

        return _field.Length == 0 ? null : _field.ToString();
    }

    private string Quoted()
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
            return _field.ToString();
        }
    }
}

/// <summary>Reading a whole frame from separated values, and writing one as them.</summary>
internal static class FrameCsv
{
    public static FrameValue Parse(TextReader input, char separator, FrameReading reading)
    {
        var reader = new CsvReader(input, separator, reading.Function);
        var fields = new List<string?>();
        do
        {
            if (!reader.Read(fields)) return FrameText.Frame(reading, [], [], 0, _ => "");
        } while (reader.IsBlank);

        var names = FrameText.Names(fields);
        var columns = names.Select(_ => new List<string?>()).ToArray();
        var lines = new List<int>();
        while (reader.Read(fields))
        {
            // Where there is one column, an empty line is a row in which it is missing.
            if (reader.IsBlank && columns.Length > 1) continue;
            if (fields.Count != columns.Length)
            {
                var count = $"{fields.Count} field{(fields.Count == 1 ? "" : "s")}";
                throw EvalException.About(
                    $"{reading.Function}: line {reader.Line} has {count}, but the header has {columns.Length}",
                    new CallFault(Spot.Arg(0), "Rows of different lengths", $"line {reader.Line} of the data has {count}")
                    {
                        Hint = fields.Count < columns.Length
                            ? $"Add {(columns.Length - fields.Count == 1 ? "a field" : $"{columns.Length - fields.Count} fields")} to line {reader.Line}, left empty where there is no value."
                            : $"Take the extra fields off line {reader.Line}, or name them in the header. A field with a separator in it goes in quotes."
                    });
            }
            for (var i = 0; i < columns.Length; i++) columns[i].Add(fields[i]);
            lines.Add(reader.Line);
        }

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
