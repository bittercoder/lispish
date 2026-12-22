using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Lispish.Terminal;

/// <summary>The size in pixels of a cell of the terminal; Guessed when it could not be found out.</summary>
public readonly record struct CellSize(int Width, int Height, bool Guessed = false);

/// <summary>What the terminal says of its window: size in cells and in pixels (the pixels are 0 when it does not say).</summary>
public readonly record struct WindowSize(int Columns, int Rows, int XPixels, int YPixels);

/// <summary>Finds how big the cells of the terminal are, so that pictures can be drawn at the pixels it has.</summary>
public static partial class TerminalCells
{
    /// <summary>The cells of a screen at twice the density, for when the terminal does not say.</summary>
    public static readonly CellSize Default = new(20, 40, Guessed: true);

    /// <summary>
    /// From the pixel size of the window (the ioctl), else the answer to CSI 16 t (the cell size), else CSI 14 t (the text area,
    /// divided by the cells), else <see cref="Default"/>.
    /// </summary>
    public static CellSize Detect(Func<WindowSize?> window, Func<string, string?> query)
    {
        var size = window();
        if (size is { Columns: > 0, Rows: > 0, XPixels: > 0, YPixels: > 0 } w)
            return new CellSize(w.XPixels / w.Columns, w.YPixels / w.Rows);
        if (query("\u001b[16t") is { } cells && CellReport().Match(cells) is { Success: true } m1
            && int.Parse(m1.Groups[2].Value, CultureInfo.InvariantCulture) is > 0 and var width && int.Parse(m1.Groups[1].Value, CultureInfo.InvariantCulture) is > 0 and var height)
            return new CellSize(width, height);
        if (size is { Columns: > 0, Rows: > 0 } c && query("\u001b[14t") is { } area && AreaReport().Match(area) is { Success: true } m2
            && int.Parse(m2.Groups[2].Value, CultureInfo.InvariantCulture) / c.Columns is > 0 and var cw
            && int.Parse(m2.Groups[1].Value, CultureInfo.InvariantCulture) / c.Rows is > 0 and var ch)
            return new CellSize(cw, ch);
        return Default;
    }

    [GeneratedRegex(@"\u001b\[6;(\d+);(\d+)t")]
    private static partial Regex CellReport();

    [GeneratedRegex(@"\u001b\[4;(\d+);(\d+)t")]
    private static partial Regex AreaReport();

    /// <summary>The real terminal's cell size: its window, then asking it (when both input and output are the terminal).</summary>
    public static CellSize ForConsole()
    {
        try
        {
            // a terminal that does not answer in time may answer later, so it is not asked again
            var silent = false;
            return Detect(Window, request =>
            {
                if (silent) return null;
                var reply = Ask(request);
                silent = reply is null;
                return reply;
            });
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            return Default;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinSize { public ushort Rows, Columns, XPixels, YPixels; }

    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(int fd, ulong request, ref WinSize size);

    private static WindowSize? Window()
    {
        // ioctl takes variadic arguments, which Apple's arm64 passes differently from a fixed call: there the terminal is asked instead
        var macIntel = OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.X64;
        if (Console.IsOutputRedirected || !(OperatingSystem.IsLinux() || macIntel)) return null;
        var request = macIntel ? 0x40087468UL : 0x5413UL; // TIOCGWINSZ
        var size = new WinSize();
        return Ioctl(1, request, ref size) == 0 ? new WindowSize(size.Columns, size.Rows, size.XPixels, size.YPixels) : null;
    }

    /// <summary>Writes a query and reads the report up to its final t, for a tenth of a second at most.</summary>
    private static string? Ask(string request)
    {
        if (Console.IsOutputRedirected || Console.IsInputRedirected || OperatingSystem.IsWindows()) return null;
        // The terminal stops echoing what it is sent only once the console is set up for reading keys, which asking whether there
        // is one does. If that came after the query, a terminal that answers at once would be echoed as ^[[6;28;14t.
        _ = Console.KeyAvailable;
        Console.Out.Write(request);
        Console.Out.Flush();
        var reply = new System.Text.StringBuilder();
        var deadline = DateTime.UtcNow.AddMilliseconds(100);
        while (DateTime.UtcNow < deadline)
        {
            if (!Console.KeyAvailable) { Thread.Sleep(2); continue; }
            var key = Console.ReadKey(intercept: true).KeyChar;
            if (reply.Length == 0 && key != '\u001b') continue; // typed ahead, not the reply, which begins with an escape
            reply.Append(key);
            if (key == 't') return reply.ToString();
        }

        return null;
    }
}
