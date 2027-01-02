using Lispish.LanguageServer;

namespace Lispish;

/// <summary>
/// <c>lispish check</c>: reports what is wrong with a project or a file that can be told without running any of it. That
/// is what an editor shows, from the same code, and whether the project and its packages can be loaded.
/// </summary>
internal static class Check
{
    // The severities of the protocol that the server speaks.
    private const int Error = 1, Warning = 2;

    /// <summary>
    /// Returns the exit code: 1 if there is an error or a warning. A deprecated name that is still in use is shown and
    /// does not count, as it still works.
    /// </summary>
    /// <param name="make">What makes an evaluator, which a host that adds forms of its own gives.</param>
    /// <param name="json">Whether each finding is written as <see cref="DiagnosticJson"/>, one to a line.</param>
    public static int Run(
        string path, TextWriter output, TextWriter errors, bool color = false, Func<Evaluator>? make = null,
        bool json = false)
    {
        try
        {
            var (files, wrong, doubtful, deprecated, _, note) = Look(path, errors, color, make, json: json);
            var found = string.Join(", ", new[]
            {
                wrong > 0 ? Suggest.Plural(wrong, "error") : null,
                doubtful > 0 ? Suggest.Plural(doubtful, "warning") : null,
                deprecated == 1 ? "1 use of a deprecated name"
                : deprecated > 1 ? $"{deprecated} uses of deprecated names" : null
            }.OfType<string>());
            output.WriteLine($"Checked {Suggest.Plural(files, "file")}: {(found.Length > 0 ? found : "no problems")}.");
            if (note is not null) output.WriteLine(note);
            return wrong + doubtful > 0 ? 1 : 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(json ? DiagnosticJson.Render(e) : DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    /// <summary>What was looked at: how many of each there are, and what each says of which file.</summary>
    /// <param name="Messages">With each file as it is named from the folder that was looked at.</param>
    /// <param name="StrictNote">How to turn strict mode off, where it reported any of them.</param>
    public sealed record Found(
        int Files, int Errors, int Warnings, int Deprecated, IReadOnlyList<(string File, string Message)> Messages,
        string? StrictNote);

    /// <summary>Looks at what <see cref="Run"/> would, and shows what it finds.</summary>
    /// <param name="libraries">Whether to judge the <c>.csproj</c> of a library, which says what of the folder above it
    /// does.</param>
    /// <param name="built">The library that the folder holds, where it has been built already.</param>
    public static Found Look(
        string path, TextWriter errors, bool color = false, Func<Evaluator>? make = null, bool libraries = true,
        Library.Opened? built = null, bool json = false)
    {
        void Report(Diagnostic diagnostic, string? message = null) => errors.WriteLine(
            json ? DiagnosticJson.Finding(diagnostic, message) : DiagnosticRenderer.Render(diagnostic, color));

        // It is given the packages' extensions, so that what they add is known.
        var evaluator = (make ?? (() => new Evaluator()))();
        var (folder, files, alone, project) = Files(path, evaluator);
        built ??= project is null
            ? OpenedAt(alone ? Path.GetDirectoryName(files[0])! : folder, alone)
            : null;
        built?.Give(evaluator);
        int wrong = 0, doubtful = 0, deprecated = 0, strict = 0;
        var said = new List<(string, string)>();
        var checker = new Checker(
            () => evaluator,
            project is not null ? ProjectLibraries.Loaded(project)
            : built is not null ? ProjectLibraries.Loaded(built.Ids) : null);
        // Mistakes in a required or loaded file also stop the named file, so those files are checked too.
        if (alone)
            files = [files[0], .. Checked(checker.Reach(files[0]).Skip(1))];
        else checker.Folder(folder);
        foreach (var file in files)
        {
            var (text, findings) = checker.Check(file);
            var index = new TextIndex(text);
            foreach (var finding in findings.Where(f => f.Severity <= Warning).OrderBy(f => f.Range.Start))
            {
                if (finding.Code == "deprecated") deprecated++;
                else if (finding.Severity == Error) wrong++;
                else doubtful++;
                if (finding.IsOfStrictMode) strict++;
                said.Add((Path.GetRelativePath(folder, file), finding.Message));
                if (finding.Parse is { } unparsed)
                {
                    unparsed.Code = new SourceText(file, text);
                    errors.WriteLine(
                        json ? DiagnosticJson.Render(unparsed, "check") : DiagnosticRenderer.Render(unparsed, color));
                }
                else
                {
                    var shown = finding.Whole is { } whole
                        ? Here(whole) with { IsWarning = finding.Severity == Warning, Source = new SourceText(file, text) }
                        : Shown(finding, file, text, index);
                    Report(shown, finding.Message);
                }
            }
        }

        if (!alone && project is null && Library.MarkedIn(folder) is { Count: > 1 } several)
        {
            var warning = new Diagnostic("More than one library in one folder, so none was built")
            {
                IsWarning = true,
                Hint = "Names that their C# adds may be reported as unknown. Keep each in a folder of its own: "
                       + string.Join(", ", several.Select(Path.GetFileName)) + "."
            };
            doubtful++;
            said.Add((Path.GetFileName(several[0]), warning.Title));
            Report(warning);
        }

        // A library's module names are judged where it is made, as far as its .csproj tells.
        if (!alone && libraries)
            foreach (var (file, diagnostic) in LibraryCheck.Run(folder).Concat(LibraryCheck.Settings(folder)))
            {
                doubtful++;
                said.Add((Path.GetRelativePath(folder, file), diagnostic.Title));
                Report(diagnostic);
            }

        return new Found(files.Count, wrong, doubtful, deprecated, said,
            strict > 0 ? HowToTurnStrictOff(folder, project is not null) : null);
    }

    private static string HowToTurnStrictOff(string folder, bool inProject)
    {
        var whole = inProject ? $", or {Upgrade.LooseClause} in {Project.FileName}"
            : Library.Above(folder, "check", passOverSeveral: true) is { } library
                ? $", or {Library.LooseMetadata} in {Path.GetFileName(library.Csproj)}"
                : "";
        return $"To turn strict mode off, write (language :types :loose) at the top of a file{whole}.";
    }

    // The library that what is checked is in, built where only that tells what names there are.
    private static Library.Opened? OpenedAt(string folder, bool alone)
    {
        var library = alone
            ? Library.Above(folder, "check", passOverSeveral: true)
            : Library.Find(folder, "check", passOverSeveral: true);
        // Where the .csproj shows that the package would be refused, that is said of each file, further on.
        return library is not { HasReferences: true } || LibraryCheck.Run(library.Folder).Any()
            ? null
            : library.Open("check");
    }

    // What to check, and the folder that names are shown from. A project is read, held to its version of Lispish and has
    // its packages loaded, none of which runs any of the program. A file named by itself is checked on its own.
    private static (string Folder, IReadOnlyList<string> Files, bool Alone, Project? Project) Files(
        string path, Evaluator evaluator)
    {
        if (Project.Find(path) is { } file)
        {
            var project = Project.Open(file, evaluator);
            return (project.Folder, Sources(project.Folder), false, project);
        }

        var full = Path.GetFullPath(path);
        if (File.Exists(full))
        {
            var beside = Path.GetDirectoryName(full)!;
            var around = Project.FindAbove(beside) is { } owner ? Project.Open(owner, evaluator) : null;
            return (around?.Folder ?? beside, [full], true, around);
        }

        if (!Directory.Exists(full))
            throw EvalException.CommandLine($"check: there is no file or folder {path}", "Nothing to check",
                "Name a .lsp file, or the folder of a project.");
        var files = Sources(full);
        // A library may be C# alone.
        return files.Count > 0 || Library.MarkedIn(full).Count > 0
            ? (full, files, false, null)
            : throw EvalException.CommandLine($"check: there is no .lsp file in {path}", "Nothing to check",
                "Name a folder that holds .lsp files, or a .lsp file.");
    }

    /// <summary>The .lsp files under a folder, but for project.lsp and what is in folders that hold no source.</summary>
    internal static IReadOnlyList<string> Sources(string folder) =>
        [.. Checked(Workspace.Scan(folder))];

    private static IEnumerable<string> Checked(IEnumerable<string> files) => files
        .Where(f => ProjectFiles.IsSourceFile(f) && Path.GetFileName(f) != Project.FileName)
        .Order(StringComparer.Ordinal);

    // The places of a diagnostic made while looking at a text are in a source with no name, so they are taken to be in
    // this one.
    private static Diagnostic Here(Diagnostic diagnostic)
    {
        static SourcePosition Placed(SourcePosition at) => at.IsKnown ? new SourcePosition(at.Line, at.Column) : at;
        return diagnostic with
        {
            Primary = diagnostic.Primary is { } primary ? primary with { At = Placed(primary.At) } : null,
            Secondary = [.. diagnostic.Secondary.Select(l => l with { At = Placed(l.At) })],
            Fixes = [.. diagnostic.Fixes.Select(f => f with { Edits = [.. f.Edits.Select(e => e with { At = Placed(e.At) })] })]
        };
    }

    // A finding, as it is shown in a terminal.
    private static Diagnostic Shown(Finding finding, string file, string text, TextIndex index)
    {
        var (line, character) = index.PositionOf(finding.Range.Start);
        var (endLine, endCharacter) = index.PositionOf(finding.Range.End);
        return new Diagnostic(finding.Message)
        {
            IsWarning = finding.Severity == Warning,
            Primary = new Label(new SourcePosition(line + 1, character + 1))
            {
                Length = endLine == line ? endCharacter - character : 0
            },
            Source = new SourceText(file, text),
            Hint = finding.Hint
        };
    }
}
