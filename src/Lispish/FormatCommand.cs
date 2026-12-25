using System.Globalization;
using System.Text;

namespace Lispish;

/// <summary><c>lispish fmt</c>: formats files in place, or standard input to standard output.</summary>
public static class FormatCommand
{
    private const string Usage = "Usage: lispish fmt [--width columns] [--check] [file or folder ...]";

    /// <returns>0; 1 if <c>--check</c> found a file that is not formatted; 2 if something could not be done.</returns>
    /// <param name="terminal">Whether the input is typed at a terminal, where silence would look like a hang.</param>
    public static int Run(
        IReadOnlyList<string> args, TextReader input, TextWriter output, TextWriter errors, bool terminal = false)
    {
        int? width = null;
        var check = false;
        var paths = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--check") check = true;
            else if (args[i] == "--width" && i + 1 < args.Count
                     && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var columns)
                     && columns > 0)
            {
                width = columns;
                i++;
            }
            else if (args[i].StartsWith('-'))
            {
                errors.WriteLine(Usage);
                return 2;
            }
            else paths.Add(args[i]);
        }

        var (untidy, failed) = (false, false);
        if (paths.Count == 0 && terminal)
            errors.WriteLine("lispish fmt: reading code to format from standard input. End it with Ctrl+D "
                             + "(Ctrl+Z then Enter on Windows). To format the files of a folder, name it: lispish fmt .");
        if (paths.Count == 0) Try("<input>", () =>
        {
            var source = input.ReadToEnd();
            var formatted = Formatter.Format(source, width);
            if (!check) output.Write(formatted);
            else untidy |= formatted != source;
        });

        foreach (var path in paths) Try(path, () =>
        {
            if (!Directory.Exists(path)) FormatFile(path);
            else
                foreach (var file in LanguageServer.Workspace.Scan(path, unreadable: Unreadable)
                             .Where(ProjectFiles.IsSourceFile).Order(StringComparer.Ordinal))
                    Try(file, () => FormatFile(file));
        });

        return failed ? 2 : untidy && check ? 1 : 0;

        void FormatFile(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var mark = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
            // Strict, so that a file that is not UTF-8 is left alone rather than damaged.
            var source = new UTF8Encoding(false, throwOnInvalidBytes: true)
                .GetString(bytes.AsSpan(mark ? Encoding.UTF8.Preamble.Length : 0));
            var formatted = Formatter.Format(source, width);
            if (formatted == source) return;

            untidy = true;
            if (!check) File.WriteAllText(path, formatted, new UTF8Encoding(mark));
            output.WriteLine(path);
        }

        void Unreadable(string folder, Exception e)
        {
            failed = true;
            errors.WriteLine($"{folder}: {e.Message.ReplaceLineEndings(" ")}");
        }

        void Try(string name, Action action)
        {
            try
            {
                action();
            }
            catch (ParseException e)
            {
                failed = true;
                e.Code = e.Code! with { Name = name };
                errors.WriteLine(DiagnosticRenderer.Render(e, errors == Console.Error && DiagnosticRenderer.ColorsStandardError));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                failed = true;
                // .NET's words for bytes that are no text are about its decoder.
                var why = e is DecoderFallbackException ? "not UTF-8 text, so it was not formatted" : e.Message;
                errors.WriteLine($"{name}: {why.ReplaceLineEndings(" ")}");
            }
        }
    }
}
