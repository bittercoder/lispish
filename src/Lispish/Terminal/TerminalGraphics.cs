using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Text;

namespace Lispish.Terminal;

/// <summary>Shows displays in a terminal, drawing those that have an image form and writing the text of the rest.</summary>
public sealed class TerminalGraphics
{
    private readonly TextWriter _output;
    private readonly Func<int> _columns;
    private readonly Lazy<CellSize> _cell;
    private readonly IReadOnlyList<IImageRasterizer> _rasterizers;
    private readonly Dictionary<string, byte[]> _cache = [];
    private readonly Dictionary<string, int> _ids = [];
    private readonly bool _detected;
    private readonly bool _redirected;
    private readonly string _platform;
    private string _mode = "auto";
    private bool _hinted;
    private bool _hintedPictures;

    /// <param name="output">Where text and graphics are written.</param>
    /// <param name="detected">Whether the terminal can draw kitty graphics, as <see cref="Detect"/> found.</param>
    /// <param name="columns">The width of the terminal in columns.</param>
    /// <param name="cell">The size in pixels of a cell, asked once, when the first picture is drawn.</param>
    /// <param name="platform">macos, windows or other, which says how to install what draws; this machine's if it is not given.</param>
    public TerminalGraphics(TextWriter output, bool detected, Func<int> columns, IReadOnlyList<IImageRasterizer> rasterizers,
        bool outputRedirected = false, Func<CellSize>? cell = null, string? platform = null)
    {
        (_output, _detected, _columns, _rasterizers, _redirected) = (output, detected, columns, rasterizers, outputRedirected);
        _cell = new Lazy<CellSize>(cell ?? (() => TerminalCells.Default));
        _platform = platform ?? (OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : "other");
    }

    /// <summary>
    /// What to write when a picture could not be drawn because nothing here can draw it, as lines of a comment: how to install
    /// a tool for SVG and one for diagrams, with the commands of the package manager of the platform if it has a usual one.
    /// </summary>
    public static IReadOnlyList<string> InstallHint(string platform)
    {
        const string Mmdc = "npm install -g @mermaid-js/mermaid-cli";
        return platform switch
        {
            "macos" =>
            [
                "; To draw these here, install a tool for them (Homebrew and npm):",
                ";   SVG, with rsvg-convert:  brew install librsvg",
                $";   diagrams, with mmdc:     {Mmdc}",
                "; Shown as text for now."
            ],
            "windows" =>
            [
                "; To draw these here, install a tool for them (Scoop or winget, and npm):",
                ";   SVG, with resvg:  scoop install resvg   or   winget install linebender.resvg",
                $";   diagrams, with mmdc:  {Mmdc}",
                "; Shown as text for now."
            ],
            _ => ["; Install rsvg-convert (librsvg) to draw SVG here, or mermaid-cli (mmdc) to draw diagrams. Shown as text."]
        };
    }

    /// <summary>The graphics for the real terminal, with the rasterizers that tools on the path give.</summary>
    public static TerminalGraphics ForConsole(TextWriter output)
    {
        var variables = System.Environment.GetEnvironmentVariables();
        var env = variables.Keys.Cast<string>().ToDictionary(k => k, k => variables[k]?.ToString() ?? "");
        return new TerminalGraphics(output, Detect(env, Console.IsOutputRedirected), () => Console.WindowWidth,
            Rasterizers(), Console.IsOutputRedirected, TerminalCells.ForConsole);
    }

    /// <summary>
    /// What draws for the real terminal, in the order tried: a tool on the path for SVG (rsvg-convert, resvg), which draws text
    /// with real fonts, then the SVG rasteriser of this library, which needs nothing, then mermaid-cli for Mermaid.
    /// </summary>
    public static IReadOnlyList<IImageRasterizer> Rasterizers(string? searchPath = null) =>
        [.. CommandRasterizer.Svg(searchPath), new SvgRasterizer(), CommandRasterizer.Mermaid(searchPath), .. CommandRasterizer.Pictures(searchPath)];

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

    /// <summary>Finds the size of a cell now, if pictures will be drawn, rather than during the first one: asking the terminal reads its keyboard.</summary>
    public void Prepare()
    {
        if (Enabled) _ = _cell.Value;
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
            foreach (var line in InstallHint(_platform)) _output.WriteLine(line);
        }

        if (Enabled && !_hintedPictures
            && display.Bundle.Any(e => e.Key is "image/jpeg" or "image/gif" or "image/webp" && !_rasterizers.Any(r => r.CanRasterize(e.Key))))
        {
            _hintedPictures = true;
            _output.WriteLine("; Install ImageMagick (magick) to draw JPEG, GIF and WebP here (or sips). Shown as text.");
        }
    }

    // A picture has a blank line above it, so that it does not touch the command it answers, and a margin at its left.
    private const int Indent = 2;

    private int Columns => Math.Max(1, _columns());

    // What a picture may take of the width: the terminal's without its margin, but at least a column.
    private int Room => Math.Max(1, Columns - Indent);

    private bool Draw(Display display)
    {
        // An image comes before the form it was drawn from, which a tool would have to draw, and it is quick and the same each time.
        foreach (var (mediaType, data) in display.Bundle.OrderBy(e => e.Key.StartsWith("image/") ? 0 : 1))
        {
            if (Png(mediaType, data) is not { } png) continue;
            // an image that fits is shown as it is, at its pixels; one that does not is scaled by the terminal to the columns, as
            // is any when the size of a cell is a guess (the columns are those of its pixels at the cells guessed)
            var cell = _cell.Value;
            var columns = KittyGraphics.PixelSize(png) is not { } size ? (int?)null
                : size.Width > Room * cell.Width ? Room
                : cell.Guessed ? Math.Max(1, (size.Width + cell.Width - 1) / cell.Width)
                : (int?)null;
            int? id = null;
            if (display.UpdateId is { } updateId)
            {
                if (_ids.TryGetValue(updateId, out var old)) _output.Write(KittyGraphics.Delete(old));
                id = _ids[updateId] = _ids.GetValueOrDefault(updateId, _ids.Count + 1);
            }

            _output.WriteLine();
            _output.Write($"\u001b[{Indent}C"); // the margin, by moving the cursor, as the picture is put where it is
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

        // a JPEG, GIF or WebP is base64, which a tool turns into a PNG; the tool does not need to know the size

        var size = Target(mediaType, data);
        var key = mediaType + ":" + size.Width + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
        if (_cache.TryGetValue(key, out var png)) return png;
        // the first that can draw it and does: one that cannot draw a document gives way to the next
        foreach (var rasterizer in _rasterizers.Where(r => r.CanRasterize(mediaType)))
        {
            png = rasterizer.Rasterize(mediaType, data, size);
            if (png is null) continue;
            _cache[key] = png; // a failure may be a passing one, so it is tried again
            return png;
        }

        return null;
    }

    /// <summary>
    /// The pixels to draw at: a column for each 10 pixels of the document (as its size says), so the picture is as big as it
    /// would be on a screen, but no wider than the terminal. The scale is the cells' pixels to ten.
    /// </summary>
    private RasterSize Target(string mediaType, string data)
    {
        var cell = _cell.Value;
        var fit = Room;
        var natural = mediaType == "image/svg+xml" ? SvgWidth(data) : null;
        var columns = natural is { } w ? Math.Clamp((int)Math.Ceiling(w / 10), 1, fit) : fit;
        return new RasterSize(columns * cell.Width, cell.Width / 10.0);
    }

    /// <summary>The width of an SVG document in CSS pixels, from the viewBox or width of its root, or null.</summary>
    private static double? SvgWidth(string svg)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(svg), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            if (!reader.ReadToFollowing("svg") && reader.NodeType != XmlNodeType.Element) return null;
            double? Number(string? text) => text is not null && double.TryParse(text.Trim().Replace("px", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
            var box = reader.GetAttribute("viewBox")?.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            return box is { Length: 4 } ? Number(box[2]) : Number(reader.GetAttribute("width"));
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
