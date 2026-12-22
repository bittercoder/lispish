using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Lispish.Terminal;

/// <summary>
/// Rasterizes by running a command line tool on a temporary file. The arguments are passed as an array, never through a
/// shell, with {in} and {out} standing for the paths of the input and output files. The size arguments are added when a size
/// is asked for, with {w} for its pixel width and {scale} for its scale. Data that is base64 (a JPEG, say) is written to the
/// input file as the bytes it stands for.
/// </summary>
public sealed class CommandRasterizer(string mediaType, string tool, IReadOnlyList<string> arguments, string inputExtension,
    string? searchPath = null, TimeSpan? timeout = null, IReadOnlyList<string>? sizeArguments = null, bool base64Input = false) : IImageRasterizer
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(30);

    /// <summary>Draws Mermaid diagrams with mermaid-cli.</summary>
    public static CommandRasterizer Mermaid(string? searchPath = null) =>
        new("text/vnd.mermaid", "mmdc", ["-q", "-i", "{in}", "-o", "{out}"], ".mmd", searchPath,
            sizeArguments: ["-s", "{scale}"]);

    /// <summary>Draws SVG with rsvg-convert, or resvg.</summary>
    public static IImageRasterizer[] Svg(string? searchPath = null) =>
    [
        new CommandRasterizer("image/svg+xml", "rsvg-convert", ["-f", "png", "-o", "{out}", "{in}"], ".svg", searchPath, sizeArguments: ["-w", "{w}"]),
        new CommandRasterizer("image/svg+xml", "resvg", ["{in}", "{out}"], ".svg", searchPath, sizeArguments: ["-w", "{w}"]),
    ];

    /// <summary>Converts JPEG, GIF and WebP to PNG with sips (which macOS has) or ImageMagick.</summary>
    public static IImageRasterizer[] Pictures(string? searchPath = null) =>
    [
        .. new[] { ("image/jpeg", ".jpg"), ("image/gif", ".gif"), ("image/webp", ".webp") }.SelectMany(p => new IImageRasterizer[]
        {
            new CommandRasterizer(p.Item1, "sips", ["-s", "format", "png", "{in}", "--out", "{out}"], p.Item2, searchPath, base64Input: true),
            new CommandRasterizer(p.Item1, "magick", ["{in}[0]", "{out}"], p.Item2, searchPath, base64Input: true),
        }),
    ];

    public bool CanRasterize(string type) => type == mediaType && Find() is not null;

    public byte[]? Rasterize(string type, string data, RasterSize? size = null)
    {
        if (type != mediaType || Find() is not { } executable) return null;
        var directory = Directory.CreateTempSubdirectory("lispish-");
        try
        {
            var input = Path.Combine(directory.FullName, "in" + inputExtension);
            var output = Path.Combine(directory.FullName, "out.png");
            if (base64Input)
            {
                var bytes = new byte[data.Length];
                if (!Convert.TryFromBase64String(data, bytes, out var written)) return null;
                File.WriteAllBytes(input, bytes.AsSpan(0, written).ToArray());
            }
            else File.WriteAllText(input, data, new UTF8Encoding(false));

            var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true };
            var all = size is null ? arguments : [.. sizeArguments ?? [], .. arguments];
            foreach (var argument in all) start.ArgumentList.Add(argument.Replace("{in}", input).Replace("{out}", output)
                .Replace("{w}", size?.Width.ToString(CultureInfo.InvariantCulture) ?? "").Replace("{scale}", size?.Scale.ToString("0.##", CultureInfo.InvariantCulture) ?? ""));
            using var process = Process.Start(start);
            if (process is null) return null;
            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(_timeout))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            return process.ExitCode == 0 && File.Exists(output) ? File.ReadAllBytes(output) : null;
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            try { directory.Delete(recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private string? Find()
    {
        var path = searchPath ?? System.Environment.GetEnvironmentVariable("PATH") ?? "";
        var names = OperatingSystem.IsWindows() ? new[] { tool + ".exe", tool + ".cmd", tool } : [tool];
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate)) return candidate;
            }

        return null;
    }
}
