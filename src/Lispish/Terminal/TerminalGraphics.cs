using System.Security.Cryptography;
using System.Text;

namespace Lispish.Terminal;

/// <summary>Shows displays in a terminal, drawing those that have an image form and writing the text of the rest.</summary>
public sealed class TerminalGraphics
{
    private readonly TextWriter _output;
    private readonly Func<int> _columns;
    private readonly IReadOnlyList<IImageRasterizer> _rasterizers;
    private readonly Dictionary<string, byte[]> _cache = [];
    private readonly Dictionary<string, int> _ids = [];
    private readonly bool _detected;
    private readonly bool _redirected;
    private string _mode = "auto";
    private bool _hinted;

    /// <param name="output">Where text and graphics are written.</param>
    /// <param name="detected">Whether the terminal can draw kitty graphics, as <see cref="Detect"/> found.</param>
    /// <param name="columns">The width of the terminal in columns.</param>
    public TerminalGraphics(TextWriter output, bool detected, Func<int> columns, IReadOnlyList<IImageRasterizer> rasterizers,
        bool outputRedirected = false)
    {
        (_output, _detected, _columns, _rasterizers, _redirected) = (output, detected, columns, rasterizers, outputRedirected);
    }

    /// <summary>The graphics for the real terminal, with the rasterizers that tools on the path give.</summary>
    public static TerminalGraphics ForConsole(TextWriter output)
    {
        var variables = System.Environment.GetEnvironmentVariables();
        var env = variables.Keys.Cast<string>().ToDictionary(k => k, k => variables[k]?.ToString() ?? "");
        return new TerminalGraphics(output, Detect(env, Console.IsOutputRedirected), () => Console.WindowWidth,
            Rasterizers(), Console.IsOutputRedirected);
    }

    /// <summary>
    /// What draws for the real terminal, in the order tried: the SVG rasteriser of this library, which needs nothing, then the
    /// tools on the path for what it cannot draw (SVG that goes beyond what flow/->svg writes) and for Mermaid.
    /// </summary>
    public static IReadOnlyList<IImageRasterizer> Rasterizers(string? searchPath = null) =>
        [new SvgRasterizer(), .. CommandRasterizer.Svg(searchPath), CommandRasterizer.Mermaid(searchPath)];

    /// <summary>auto (what was detected), kitty (always), or off (never).</summary>
    public string Mode
    {
        get => _mode;
        set => _mode = value is "auto" or "kitty" or "off" ? value : throw new ArgumentException($"graphics mode must be auto, kitty or off, not {value}");
    }

    public bool Enabled => !_redirected && _mode switch { "kitty" => true, "off" => false, _ => _detected };

    /// <summary>
    /// Whether to draw kitty graphics: not if output is redirected, or LISPISH_GRAPHICS is off; yes if it is kitty; otherwise
    /// if the environment names a terminal that does, and it is not inside tmux or screen.
    /// </summary>
    public static bool Detect(IReadOnlyDictionary<string, string> env, bool outputRedirected)
    {
        if (outputRedirected) return false;
        switch (env.GetValueOrDefault("LISPISH_GRAPHICS"))
        {
            case "off": return false;
            case "kitty": return true;
        }

        var term = env.GetValueOrDefault("TERM") ?? "";
        if (env.ContainsKey("TMUX") || env.ContainsKey("STY") || term.StartsWith("screen") || term.StartsWith("tmux")) return false;
        return env.GetValueOrDefault("TERM_PROGRAM") is "ghostty" or "WezTerm" || env.ContainsKey("KITTY_WINDOW_ID")
            || term is "xterm-kitty" or "xterm-ghostty" || env.Keys.Any(k => k.StartsWith("REX_"));
    }

    /// <summary>Writes the display: an image and a newline if one can be drawn, otherwise its plain text.</summary>
    public void Show(Display display)
    {
        if (Enabled && Draw(display))
            return;

        _output.WriteLine(display.PlainText);
        if (Enabled && !_hinted && display.Bundle.Any(e => e.Key is "text/vnd.mermaid" or "image/svg+xml"))
        {
            _hinted = true;
            _output.WriteLine("; Install mermaid-cli (mmdc) to draw diagrams, or rsvg-convert to draw SVG that is beyond this program, here. Shown as text.");
        }
    }

    private bool Draw(Display display)
    {
        // An image comes before the form it was drawn from, which a tool would have to draw, and it is quick and the same each time.
        foreach (var (mediaType, data) in display.Bundle.OrderBy(e => e.Key.StartsWith("image/") ? 0 : 1))
        {
            if (Png(mediaType, data) is not { } png) continue;
            var columns = KittyGraphics.PixelSize(png) is { } size ? KittyGraphics.FitColumns(size.Width, _columns()) : (int?)null;
            int? id = null;
            if (display.UpdateId is { } updateId)
            {
                if (_ids.TryGetValue(updateId, out var old)) _output.Write(KittyGraphics.Delete(old));
                id = _ids[updateId] = _ids.GetValueOrDefault(updateId, _ids.Count + 1);
            }

            _output.Write(KittyGraphics.Transmit(png, columns, id: id));
            _output.WriteLine();
            return true;
        }

        return false;
    }

    private byte[]? Png(string mediaType, string data)
    {
        if (mediaType == "text/plain") return null;
        if (mediaType == "image/png")
        {
            try { return Convert.FromBase64String(data); } catch (FormatException) { return null; }
        }

        var key = mediaType + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
        if (_cache.TryGetValue(key, out var png)) return png;
        // the first that can draw it and does: one that cannot draw a document gives way to the next
        foreach (var rasterizer in _rasterizers.Where(r => r.CanRasterize(mediaType)))
        {
            png = rasterizer.Rasterize(mediaType, data);
            if (png is null) continue;
            _cache[key] = png; // a failure may be a passing one, so it is tried again
            return png;
        }

        return null;
    }
}
