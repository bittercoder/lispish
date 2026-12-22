using System.Diagnostics;
using System.Text;

namespace Lispish.Terminal;

/// <summary>
/// Rasterizes by running a command line tool on a temporary file. The arguments are passed as an array, never through a
/// shell, with {in} and {out} standing for the paths of the input and output files.
/// </summary>
public sealed class CommandRasterizer(string mediaType, string tool, IReadOnlyList<string> arguments, string inputExtension,
    string? searchPath = null, TimeSpan? timeout = null) : IImageRasterizer
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(30);

    /// <summary>Draws Mermaid diagrams with mermaid-cli.</summary>
    public static CommandRasterizer Mermaid(string? searchPath = null) =>
        new("text/vnd.mermaid", "mmdc", ["-q", "-i", "{in}", "-o", "{out}"], ".mmd", searchPath);

    /// <summary>Draws SVG with rsvg-convert, or resvg.</summary>
    public static IImageRasterizer[] Svg(string? searchPath = null) =>
    [
        new CommandRasterizer("image/svg+xml", "rsvg-convert", ["-f", "png", "-o", "{out}", "{in}"], ".svg", searchPath),
        new CommandRasterizer("image/svg+xml", "resvg", ["{in}", "{out}"], ".svg", searchPath),
    ];

    public bool CanRasterize(string type) => type == mediaType && Find() is not null;

    public byte[]? Rasterize(string type, string data)
    {
        if (type != mediaType || Find() is not { } executable) return null;
        var directory = Directory.CreateTempSubdirectory("lispish-");
        try
        {
            var input = Path.Combine(directory.FullName, "in" + inputExtension);
            var output = Path.Combine(directory.FullName, "out.png");
            File.WriteAllText(input, data, new UTF8Encoding(false));

            var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument.Replace("{in}", input).Replace("{out}", output));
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
