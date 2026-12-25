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
    public static int Run(string path, string? to, TextWriter output, TextWriter errors, bool color = false)
    {
        try
        {
            if (Project.Find(path) is not { } file)
                throw EvalException.CommandLine($"publish: there is no {Project.FileName} at {path}",
                    "No project to publish", "Run lispish publish in the folder of a project, or name that folder.");
            var project = Project.Read(file);
            project.RequireRuntime();
            var shown = to ?? Path.Combine(path == "." ? "" : path, DefaultFolder).Replace('\\', '/');
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(to ?? Path.Combine(project.Folder, DefaultFolder)));
            RequireFree(folder, project, shown);
            RequireMain(project);
            if (project.Packages.Count > 0 && Restore.Find(project).Main is null) project.Restore(locked: false);

            var looked = Check.Look(file, errors, color);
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
                RequireListed(project, sources);
                RequireStandsAlone(staged, looked.Found, errors, color);
                Place(staged, folder);
            }
            finally
            {
                Directory.Delete(temporary, recursive: true);
            }

            var tool = IsWeb(project) ? "lispish-web" : "lispish";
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

    private static void RequireMain(Project project)
    {
        var relative = Path.GetRelativePath(project.Folder, project.Main);
        var parts = relative.Split(Path.DirectorySeparatorChar);
        if (Within(project.Folder, project.Main) && !LeftOut(parts[0], top: true)
            && !parts.Skip(1).Any(p => LeftOut(p, top: false)))
            return;

        var written = project.MainWritten;
        throw new EvalException($"publish: {written.ToSyntax()} is not part of what is published", written.Position)
        {
            Explain = where => new Diagnostic("Main file is not published")
            {
                Primary = new Label(where, "publish leaves this file out"),
                Hint = $"Keep the program in the project's folder, such as src/, and not in tests, bin or obj."
            }
        };
    }

    // What has no part in running the program, or may hold a secret.
    private static bool LeftOut(string name, bool top) =>
        name.StartsWith('.') || name is "bin" or "obj" or "node_modules"
        || name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase)
        || (top && name is Testing.Folder or "Dockerfile");

    // Fills a folder with what is to be published, and returns the sources that were copied, where they are from.
    private static List<string> Stage(Project project, string output, string staged)
    {
        var sources = new List<string>();
        Copy(project.Folder, staged, top: true);
        var packages = Path.Combine(project.Folder, Restore.FolderName);
        if (project.Packages.Count > 0) CopyAll(packages, Path.Combine(staged, Restore.FolderName));
        File.WriteAllText(Path.Combine(staged, Marker), $"Published by lispish {LispishVersion.Current}.\n");
        return sources;

        void Copy(string from, string to, bool top)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from))
            {
                var name = Path.GetFileName(file);
                if (LeftOut(name, top) && !(top && name == Testing.Folder)) continue;
                File.Copy(file, Path.Combine(to, name));
                if (name.EndsWith(".lsp", StringComparison.Ordinal) && !(top && name == Project.FileName)) sources.Add(file);
            }

            foreach (var inner in Directory.GetDirectories(from))
            {
                var name = Path.GetFileName(inner);
                if (LeftOut(name, top) || Holds(inner) || Path.GetFullPath(inner) == output) continue;
                // A link to a folder that holds it would be followed forever.
                if (new DirectoryInfo(inner).ResolveLinkTarget(returnFinalTarget: true) is { } target
                    && Within(target.FullName, inner))
                    continue;
                Copy(inner, Path.Combine(to, name), top: false);
            }
        }
    }

    private static void CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var inner in Directory.GetDirectories(from))
            CopyAll(inner, Path.Combine(to, Path.GetFileName(inner)));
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
        string staged, IReadOnlyList<(string, string)> before, TextWriter errors, bool color)
    {
        var said = new StringWriter();
        var after = Check.Look(Path.Combine(staged, Project.FileName), said, color).Found;
        if (!after.Except(before).Any()) return;
        errors.WriteLine(said.ToString()
            .Replace("/private" + staged + Path.DirectorySeparatorChar, "")
            .Replace(staged + Path.DirectorySeparatorChar, "").TrimEnd());
        throw EvalException.CommandLine(
            "publish: nothing was published, as the folder would not run on its own", "Published folder would not run",
            "Keep what the program requires and loads in the project's folder, and out of tests, bin and obj.",
            said: "The warnings above are of the folder that would be published, and not of the project.");
    }

    // Filled beside the folder and then put in its place, so that what is there is always whole.
    private static void Place(string staged, string folder)
    {
        var made = folder + ".new";
        var old = folder + ".old";
        foreach (var left in new[] { made, old })
        {
            if (!Directory.Exists(left)) continue;
            if (!Holds(left))
                throw EvalException.CommandLine(
                    $"publish: {Path.GetFileName(left)} is in the way", "Folder in the way",
                    "Move that folder, which is beside the one to publish to and which publish did not write.");
            Directory.Delete(left, recursive: true);
        }

        CopyAll(staged, made);
        if (Directory.Exists(folder)) Directory.Move(folder, old);
        Directory.Move(made, folder);
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
    }

    // As the language server tells a file that uses the host.
    private static bool IsWeb(Project project) =>
        Check.Sources(project.Folder).Any(f => File.ReadAllText(f).Contains("(defendpoints", StringComparison.Ordinal));
}
