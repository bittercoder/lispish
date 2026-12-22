using System.Buffers.Binary;
using System.Text;

namespace Lispish.Terminal;

/// <summary>The escape sequences of the kitty graphics protocol, which Kitty, Ghostty, WezTerm and Rex draw images with.</summary>
public static class KittyGraphics
{
    private const int ChunkSize = 4096;
    private const string Start = "\u001b_G";
    private const string End = "\u001b\\";

    /// <summary>
    /// Transmits a PNG and displays it at the cursor, in chunks of 4096 base64 characters. The terminal is asked not to
    /// answer (q=2). With only the columns given, it keeps the aspect of the image.
    /// </summary>
    public static string Transmit(byte[] png, int? columns = null, int? rows = null, int? id = null)
    {
        var keys = new StringBuilder("a=T,f=100,q=2");
        if (id is { } i) keys.Append(",i=").Append(i);
        if (columns is { } c) keys.Append(",c=").Append(c);
        if (rows is { } r) keys.Append(",r=").Append(r);

        var data = Convert.ToBase64String(png);
        var text = new StringBuilder();
        for (var offset = 0; offset == 0 || offset < data.Length; offset += ChunkSize)
        {
            var chunk = data.AsSpan(offset, Math.Min(ChunkSize, data.Length - offset));
            var more = offset + ChunkSize < data.Length ? 1 : 0;
            text.Append(Start).Append(offset == 0 ? keys + $",m={more}" : $"m={more}").Append(';').Append(chunk).Append(End);
        }

        return text.ToString();
    }

    /// <summary>Deletes the image with the id, and its placements.</summary>
    public static string Delete(int id) => $"{Start}a=d,d=I,i={id},q=2{End}";

    /// <summary>Deletes every image.</summary>
    public static string DeleteAll() => $"{Start}a=d,d=A,q=2{End}";

    /// <summary>The width and height in pixels of a PNG, from its header, or null if it is not one.</summary>
    public static (int Width, int Height)? PixelSize(byte[] png)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (png.Length < 24 || !png.AsSpan(0, 8).SequenceEqual(signature)) return null;
        return (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }

    /// <summary>The columns to draw an image of that many pixels in: its natural size, but no wider than the terminal.</summary>
    public static int FitColumns(int pixelWidth, int terminalColumns, int cellWidth = 10) =>
        Math.Max(1, Math.Min(terminalColumns, (pixelWidth + cellWidth - 1) / cellWidth));
}
