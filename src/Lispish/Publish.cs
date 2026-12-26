using Lispish.LanguageServer;

namespace Lispish;

/// <summary>
/// <c>lispish publish</c>: copies a project into a folder that runs on a machine with a Lispish runtime, and no .NET
/// SDK or network. It holds the sources and whatever else is in the project, its lock file and its restored packages,
/// and leaves out its tests and what builds it. Nothing is written unless what would be written checks with no errors.
/// </summary>
internal static class Publish
{
    /// <summary>The file that says a folder was published, and so may be written over.</summary>
    public const string Marker = ".lispish-published";

    private const string DefaultFolder = "bin/publish";

    /// <summary>Whether a folder is one that publish wrote.</summary>
    public static bool Holds(string folder) => File.Exists(Path.Combine(folder, Marker));

    /// <summary>Returns the exit code.</summary>
    /// <param name="to">The folder to write, or null for bin/publish in the project.</param>
    /// <param name="make">
    /// What makes an evaluator, which lispish-web gives. Without it, a web program is refused, as it cannot be checked.
    /// </param>
    public static int Run(
        string path, string? to, TextWriter output, TextWriter errors, bool color = false, Func<Evaluator>? make = null)
    {
        try
        {
            if (Project.Find(path) is not { } file)
                throw EvalException.CommandLine($"publish: there is no {Project.FileName} at {path}",
                    "No project to publish", "Run lispish publish in the folder of a project, or name that folder.");
            var project = Project.Read(file);
            project.RequireRuntime();
            // The project's folder as it was named, which a path to its project.lsp names too.
            var named = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
            var shown = to ?? Path.Combine(named == "." ? "" : named, DefaultFolder).Replace('\\', '/');
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(to ?? Path.Combine(project.Folder, DefaultFolder)));
            RequireFree(folder, project, shown);
            var web = IsWeb(project);
            if (web && make is null)
                throw EvalException.CommandLine("publish: this is a web program, which lispish-web publishes",
                    "Web program", "Run lispish-web publish, which checks it with the web forms.");
            if (project.Packages.Count > 0 && Restore.Find(project).Main is null) project.Restore(locked: false);

            var looked = Check.Look(file, errors, color, make);
            if (looked.Errors > 0)
            {
                errors.WriteLine($"Nothing was published: check found {Suggest.Plural(looked.Errors, "error")}. "
                                 + "Fix what is shown above, then publish again.");
                return 1;
            }

            var temporary = Directory.CreateTempSubdirectory("lispish-publish-").FullName;
            try
            {
                var staged = Path.Combine(temporary, "published");
                var sources = Stage(project, folder, staged);
                RequireMain(project, staged);
                RequireListed(project, sources);
                RequireStandsAlone(staged, looked.Messages, errors, color, make);
                Place(staged, folder, shown);
            }
            finally
            {
                Directory.Delete(temporary, recursive: true);
            }

            var tool = web ? "lispish-web" : "lispish";
            output.WriteLine($"Published to {shown}. Run it with: {tool} {shown}");
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    // Publishing removes what is in the folder, so it has to be one that holds nothing of anybody's.
    private static void RequireFree(string folder, Project project, string shown)
    {
        if (Within(folder, project.Folder))
            throw EvalException.CommandLine($"publish: {shown} holds the project, so it cannot be written over",
                "Output holds the project", "Name another folder with -o, such as -o out, or leave -o out.");
        if (File.Exists(folder))
            throw EvalException.CommandLine($"publish: {shown} is a file", "Output is a file",
                "Name a folder with -o, such as -o out.");
        if (Directory.Exists(folder) && !Holds(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw EvalException.CommandLine(
                $"publish: {shown} has files that publish did not write, and would remove them", "Output folder in use",
                "Name a folder that is empty or does not exist yet, or one that lispish publish wrote.");
    }

    private static bool Within(string outer, string inner)
    {
        var relative = Path.GetRelativePath(outer, inner);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
    }

    private static void RequireMain(Project project, string staged)
    {
        var copy = Path.GetFullPath(Path.GetRelativePath(project.Folder, project.Main), staged);
        if (Within(staged, copy) && File.Exists(copy)) return;

        var written = project.MainWritten;
        throw new EvalException($"publish: {written.ToSyntax()} is not part of what is published", written.Position)
        {
            Explain = where => new Diagnostic("Main file is not published")
            {
                Primary = new Label(where, "publish leaves this file out"),
                Hint = "Keep the program in the project's folder, such as src/, and not in tests, bin or obj."
            }
        };
    }

    // Fills a folder with what is to be published, and returns the sources that were copied, where they are from.
    private static List<string> Stage(Project project, string output, string staged)
    {
        var sources = new List<string>();
        Copy(project.Folder, staged, top: true);
        if (project.Packages.Count > 0)
            Folders.Copy(Path.Combine(project.Folder, Restore.FolderName), Path.Combine(staged, Restore.FolderName));
        File.WriteAllText(Path.Combine(staged, Marker), $"Published by lispish {LispishVersion.Current}.\n");
        return sources;

        // Tests and what builds the program are part of the project, and not of what runs.
        void Copy(string from, string to, bool top)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from).Where(ProjectFiles.IsSourceFile))
            {
                var name = Path.GetFileName(file);
                if (top && name == "Dockerfile") continue;
                File.Copy(file, Path.Combine(to, name));
                if (name.EndsWith(".lsp", StringComparison.Ordinal) && !(top && name == Project.FileName)) sources.Add(file);
            }

            foreach (var inner in Directory.GetDirectories(from).Where(ProjectFiles.IsSourceFolder))
            {
                var name = Path.GetFileName(inner);
                if ((top && name == Testing.Folder) || Path.GetFullPath(inner) == output) continue;
                // A link to a folder that holds it would be followed forever.
                if (new DirectoryInfo(inner).ResolveLinkTarget(returnFinalTarget: true) is { } target
                    && Within(target.FullName, inner))
                    continue;
                Copy(inner, Path.Combine(to, name), top: false);
            }
        }
    }

    // A (package ...) form restores as the program runs, which needs the SDK unless lispish restore fetched it, and it
    // fetches only what the project lists.
    private static void RequireListed(Project project, List<string> sources)
    {
        var listed = project.Listed.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            foreach (var form in Evaluator.ParseFile(file, text, SourcePosition.Intern(file, text)))
            {
                if (form is not List { Count: 3, First: Symbol { Package: null, Name: "package" } } package
                    || package[1] is not StringValue id || package[2] is not StringValue version || listed.Contains(id.Value))
                    continue;
                throw new EvalException($"publish: the package {id.Value} is not listed in {Project.FileName}",
                    id.Position)
                {
                    Explain = where => new Diagnostic("Package not listed")
                    {
                        Primary = new Label(where, "this package would not be published"),
                        Hint = $"Add it to {Project.FileName}, as in (:packages ({id.ToSyntax()} {version.ToSyntax()}))."
                    }
                };
            }
        }
    }

    // A require or load of a file that was left out, or is outside the project, is found in the copy and was not in the
    // project.
    private static void RequireStandsAlone(
        string staged, IReadOnlyList<(string, string)> before, TextWriter errors, bool color, Func<Evaluator>? make)
    {
        var said = new StringWriter();
        var after = Check.Look(
            Path.Combine(staged, Project.FileName), said, color, make, libraries: false).Messages;
        if (!after.Except(before).Any()) return;
        errors.WriteLine(said.ToString()
            .Replace("/private" + staged + Path.DirectorySeparatorChar, "")
            .Replace(staged + Path.DirectorySeparatorChar, "").TrimEnd());
        throw EvalException.CommandLine(
            "publish: nothing was published, as the folder would not run on its own", "Published folder would not run",
            "Keep what the program requires and loads in the project's folder, and out of tests, bin and obj.",
            said: "The warnings above are of the folder that would be published, and not of the project.");
    }

    // Moved beside the folder, or copied there from another disk, and then put in its place.
    private static void Place(string staged, string folder, string shown)
    {
        // Names that nothing else has.
        var id = Guid.NewGuid().ToString("N")[..8];
        var made = $"{folder}.{id}.new";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            try
            {
                Directory.Move(staged, made);
            }
            catch (IOException)
            {
                Folders.Copy(staged, made);
            }

            Folders.Replace(folder, made, $"{folder}.{id}.old");
            return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Folders.TryDelete(made);
        }

        // Thrown outside the catch, so that this is where it is seen to be raised from.
        throw EvalException.CommandLine($"publish: {shown} could not be written", "Folder could not be written",
            "Check that it can be written to, and stop any program that is running from it.");
    }

    // What is published: the project's own sources but for its tests.
    private static bool IsWeb(Project project)
    {
        var tests = Path.Combine(project.Folder, Testing.Folder) + Path.DirectorySeparatorChar;
        return Workspace.UsesWebHost(Check.Sources(project.Folder).Where(f => !f.StartsWith(tests, StringComparison.Ordinal)));
    }
}
