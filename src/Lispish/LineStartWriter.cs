using System.Text;

namespace Lispish;

/// <summary>Passes everything on to another writer, remembering whether the last thing written ended a line.</summary>
internal sealed class LineStartWriter(TextWriter inner) : TextWriter
{
    public override Encoding Encoding => inner.Encoding;

    public override IFormatProvider FormatProvider => inner.FormatProvider;

    /// <summary>True until something is written that does not end in a newline.</summary>
    public bool AtLineStart { get; set; } = true;

    public override void Write(char value)
    {
        inner.Write(value);
        AtLineStart = value == '\n';
    }

    public override void Write(string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        inner.Write(value);
        AtLineStart = value[^1] == '\n';
    }

    public override void Write(char[] buffer, int index, int count)
    {
        if (count == 0) return;
        inner.Write(buffer, index, count);
        AtLineStart = buffer[index + count - 1] == '\n';
    }

    public override void Flush() => inner.Flush();
}
