using Lispish.LanguageServer;

namespace Lispish;

/// <summary>
/// <c>lispish check</c>: reports what is wrong with a project or a file that can be told without running any of it. That
/// is what an editor shows, from the same code, and whether the project and its packages can be loaded.
/// </summary>
internal static class Check
{
    private static readonly string[] Skipped = ["bin", "obj", "node_modules"];

    // The severities of the protocol that the server speaks.
    private const int Error = 1, Warning = 2;

    /// <summary>
    /// Returns the exit code: 1 if there is an error or a warning. A deprecated name that is still in use is shown and
    /// does not count, as it still works.
    /// </summary>
    public static int Run(string path, TextWriter output, TextWriter errors, bool color = false)
    {
        try
        {
            var (folder, files) = Files(path);
            int wrong = 0, doubtful = 0, deprecated = 0;
            var server = LanguageServer.Server.ForCheck(folder);
            foreach (var file in files)
            {
                var text = File.ReadAllText(file);
                var name = Path.GetRelativePath(folder, file);
                try
                {
                    Parser.ParseAll(text);
                }
                catch (ParseException e)
                {
                    e.Code = new SourceText(file, text);
                    errors.WriteLine(DiagnosticRenderer.Render(e, color));
                    wrong++;
                    continue;
                }

                var index = new TextIndex(text);
                foreach (var finding in server.Check(file, text).Select(f => f.Diagnostic)
                             .OrderBy(d => (int)d["range"]!["start"]!["line"]!)
                             .ThenBy(d => (int)d["range"]!["start"]!["character"]!))
                {
                    var severity = (int)finding["severity"]!;
                    if (severity > Warning) continue;
                    if ((string?)finding["code"] == "deprecated") deprecated++;
                    else if (severity == Error) wrong++;
                    else doubtful++;
                    errors.WriteLine(DiagnosticRenderer.Render(Shown(finding, file, text, index, severity), color));
                }
            }

            var found = string.Join(", ", new[]
            {
                wrong > 0 ? Suggest.Plural(wrong, "error") : null,
                doubtful > 0 ? Suggest.Plural(doubtful, "warning") : null,
                deprecated == 1 ? "1 use of a deprecated name"
                : deprecated > 1 ? $"{deprecated} uses of deprecated names" : null
            }.OfType<string>());
            output.WriteLine($"Checked {Suggest.Plural(files.Count, "file")}: {(found.Length > 0 ? found : "no problems")}.");
            return wrong + doubtful > 0 ? 1 : 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    // What to check, and the folder that names are looked for in and shown from. A project is read, held to its version
    // of Lispish and has its packages loaded, none of which runs any of the program.
    private static (string Folder, IReadOnlyList<string> Files) Files(string path)
    {
        if (Project.Find(path) is { } file)
        {
            var project = Project.Read(file);
            project.RequireRuntime();
            project.LoadPackages();
            return (project.Folder, Sources(project.Folder));
        }

        var full = Path.GetFullPath(path);
        if (File.Exists(full)) return (Path.GetDirectoryName(full)!, [full]);
        if (!Directory.Exists(full))
            throw Nothing($"check: there is no file or folder {path}", "Nothing to check",
                "Name a .lsp file, or the folder of a project.");
        var files = Sources(full);
        return files.Count > 0
            ? (full, files)
            : throw Nothing($"check: there is no .lsp file in {path}", "Nothing to check",
                "Name a folder that holds .lsp files, or a .lsp file.");
    }

    private static EvalException Nothing(string message, string title, string hint) =>
        new(message, default) { Explain = _ => new Diagnostic(title) { Text = message, Hint = hint } };

    /// <summary>The .lsp files under a folder, but for project.lsp and what is in folders that hold no source.</summary>
    internal static IReadOnlyList<string> Sources(string folder)
    {
        var found = Directory.GetFiles(folder, "*.lsp").Where(f => Path.GetFileName(f) != Project.FileName).ToList();
        foreach (var inner in Directory.GetDirectories(folder))
            if (Path.GetFileName(inner) is var name && !name.StartsWith('.') && !Skipped.Contains(name))
                found.AddRange(Sources(inner));
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    // A finding of the server's, as it is shown in a terminal: its first line says what is wrong and the rest what to do.
    private static Diagnostic Shown(
        System.Text.Json.Nodes.JsonObject finding, string file, string text, TextIndex index, int severity)
    {
        var (start, end) = (finding["range"]!["start"]!, finding["range"]!["end"]!);
        var (line, character) = ((int)start["line"]!, (int)start["character"]!);
        var length = (int)end["line"]! == line ? (int)end["character"]! - character : 0;
        var message = ((string)finding["message"]!).Split('\n', 2);
        return new Diagnostic(message[0])
        {
            IsWarning = severity == Warning,
            Primary = new Label(new SourcePosition(line + 1, character + 1)) { Length = length },
            Source = new SourceText(file, text),
            Hint = message.Length > 1 ? message[1] : null
        };
    }
}
