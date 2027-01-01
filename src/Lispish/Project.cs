namespace Lispish;

/// <summary>A package a project lists, with the strings as they are written, for where they are.</summary>
internal sealed record PackageReference(StringValue Id, StringValue Version);

/// <summary>
/// What a project.lsp says: the version of Lispish it needs, the NuGet packages it uses and the file to run. It is read
/// by the reader and never evaluated.
/// </summary>
internal sealed record Project(
    string Name, VersionRequirement Requires, IReadOnlyList<PackageReference> Packages, string Main)
{
    public const string FileName = "project.lsp";

    private static string Shape => $"(project name (:lispish \"{Today}\") (:main \"app.lsp\"))";

    private static readonly string[] Clauses = ["lispish", "packages", "main", "language"];

    /// <summary>The project file, as a full path.</summary>
    public required string File { get; init; }

    /// <summary>The version asked for, as it is written.</summary>
    public required StringValue RequiresWritten { get; init; }

    /// <summary>The main file, as it is written.</summary>
    public required StringValue MainWritten { get; init; }

    /// <summary>The folder that holds the project file.</summary>
    public string Folder => Path.GetDirectoryName(File)!;

    /// <summary>The id and version of each package.</summary>
    public IReadOnlyList<(string Id, string Version)> Listed => [.. Packages.Select(p => (p.Id.Value, p.Version.Value))];

    /// <summary>Whether (:language ...) asks for strict types; null if the project does not say.</summary>
    public bool? Strict { get; init; }

    // Where the project starts, for what is missing from it.
    private SExprBase Form { get; init; } = null!;

    // Where the :packages clause is, for an error in loading them.
    private SExprBase? PackagesClause { get; init; }

    /// <summary>The project file that a path stands for: a folder that holds one, or one by name. Otherwise null.</summary>
    public static string? Find(string path)
    {
        if (Directory.Exists(path)) path = Path.Combine(path, FileName);
        else if (Path.GetFileName(path) != FileName) return null;
        return System.IO.File.Exists(path) ? Path.GetFullPath(path) : null;
    }

    /// <summary>The project.lsp in a folder, or else in the nearest folder above it that has one; null if none has.</summary>
    public static string? FindAbove(string folder)
    {
        for (var above = folder; above is not null; above = Path.GetDirectoryName(above))
            if (Find(above) is { } found) return found;
        return null;
    }

    /// <summary>
    /// The project file of which a file is the main file, looking at the nearest project.lsp in its folder or above.
    /// Null if there is none, or that one runs another file.
    /// </summary>
    /// <param name="unreadable">What is wrong with the nearest project.lsp, if it could not be read to tell.</param>
    public static string? RunBy(string file, out Exception? unreadable)
    {
        unreadable = null;
        file = OnDisk(Path.GetFullPath(file));
        if (FindAbove(Path.GetDirectoryName(file)!) is not { } project) return null;
        try
        {
            return OnDisk(Read(project).Main) == file ? project : null;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            unreadable = e;
            return null;
        }
    }

    // A path with each name in it as the disk has it. Where the disk does not tell names apart by case, a file can be
    // written in more ways than one; where it does, a path to a file that exists is already right.
    private static string OnDisk(string path)
    {
        if (Path.GetDirectoryName(path) is not { } folder) return path.ToUpperInvariant(); // the root, or a drive
        folder = OnDisk(folder);
        var name = Path.GetFileName(path);
        try
        {
            var found = Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).ToArray();
            if (!found.Contains(name) && Path.Exists(Path.Combine(folder, name)))
                name = found.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) ?? name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A folder that may be passed through but not listed.
        }

        return Path.Combine(folder, name);
    }

    /// <summary>
    /// Reads a project, checks that this Lispish can run it and loads its packages, ready for its main file to be run.
    /// </summary>
    /// <param name="evaluator">What is to run it, which is given what the packages give Lispish.</param>
    public static Project Open(string file, Evaluator? evaluator = null)
    {
        var project = Read(file);
        project.RequireRuntime();
        project.LoadPackages();
        if (evaluator is not null) project.GivePackagesTo(evaluator);
        return project;
    }

    /// <summary>Gives an evaluator what the loaded packages give Lispish.</summary>
    public void GivePackagesTo(Evaluator evaluator)
    {
        if (Packages.Count == 0) return;
        PackageException failed;
        try
        {
            evaluator.ReferencePackages([.. Listed.Select(p => p.Id)]);
            return;
        }
        catch (PackageException e)
        {
            failed = e;
        }

        // Thrown outside the catch, so that this is where it is seen to be raised from.
        throw Refused(failed, failed.Reason, failed.Hint);
    }

    private EvalException Refused(PackageException cause, string reason, string? hint) =>
        Refuse(PackagesClause!, $"package: {reason}", "Packages could not be loaded", reason, hint, cause: cause);

    /// <summary>
    /// Reads and checks a project file, loading and running nothing. A project for another version of Lispish is read
    /// too, if what this one knows of it makes sense, and its other clauses are passed over.
    /// </summary>
    /// <exception cref="EvalException">
    /// The file is wrong, or is for another version of Lispish and cannot be read by this one.
    /// </exception>
    /// <param name="needsMain">
    /// Whether the main file has to be there. Restoring does without, so that a container can restore before it copies the
    /// program.
    /// </param>
    public static Project Read(string file, bool needsMain = true)
    {
        file = Path.GetFullPath(file);
        var text = System.IO.File.ReadAllText(file);
        var id = SourcePosition.Intern(file, text);
        var forms = Evaluator.ParseFile(file, text, id);
        var start = new Symbol("project") { Position = new SourcePosition(1, 1).In(id) };

        if (forms is not [List { IsEmpty: false, First: Symbol { Package: null, Name: "project" } } form, ..])
            throw Refuse(forms.Count > 0 ? forms[0] : start,
                $"project: {FileName} starts with (project name ...)", "Not a project file",
                forms.Count > 0 ? "a project file starts with (project name ...)" : "the file has no (project ...)",
                $"Write {Shape}. To run a program, give it another file name.", length: forms.Count > 0 ? 0 : 1);

        var asked = VersionClause(form);
        if (asked is null) return Judge(file, forms, form, null, met: true, needsMain);

        var (requires, written) = Version(asked);
        var met = requires.IsMetBy(LispishVersion.Current);
        Project? project = null;
        try
        {
            project = Judge(file, forms, form, (requires, written), met, needsMain);
        }
        catch (EvalException) when (!met)
        {
            // A project for another Lispish may be written in ways that this one does not know, so what is wrong with it
            // here is that.
        }

        if (project is null) RequireRuntime(requires, written);
        return project!;
    }

    /// <summary>The (:lispish ...) clause of a (project ...), if it has one.</summary>
    internal static List? VersionClause(List project) => project.Rest.OfType<List>()
        .FirstOrDefault(c => c is { IsEmpty: false, First: KeywordValue { Name: "lispish" } });

    /// <summary>Refuses a project that this Lispish is not the right version for.</summary>
    public void RequireRuntime() => RequireRuntime(Requires, RequiresWritten);

    // Everything but whether this Lispish meets what is asked for.
    private static Project Judge(
        string file, IReadOnlyList<SExprBase> forms, List form, (VersionRequirement, StringValue)? asked, bool met,
        bool needsMain)
    {
        var items = form.ToArray()[1..];
        var named = items is [Symbol, ..];
        var clauses = items.Skip(named ? 1 : 0).ToArray();

        if (forms.Count > 1)
            throw Refuse(forms[1], $"project: {FileName} holds one (project ...) and nothing else",
                "More than the project", "nothing may follow (project ...)",
                "Move this code to the file that :main names.");
        if (!named)
            throw Refuse(items.Length > 0 ? items[0] : form, "project: the project has no name", "Missing project name",
                items.Length > 0 ? "the name of the project goes before this" : "this project has no name",
                $"Name it after project, as in {Shape}.");

        var found = new Dictionary<string, List>();
        foreach (var item in clauses)
        {
            if (item is not List { IsEmpty: false, First: KeywordValue word } clause)
                throw Refuse(item, $"project: expected a clause such as (:main \"app.lsp\"), not {item.ToSyntax()}",
                    "Not a clause", "this is not a clause",
                    $"Each part of a project is a list that starts with a keyword, as in {Shape}.");
            if (word.Name == "strict" && met) throw RetiredStrict(clause);
            if (!Clauses.Contains(word.Name))
            {
                if (!met) continue;
                string[] near = [.. Suggest.Similar(word.Name, Clauses).Select(n => ":" + n)];
                throw Refuse(word, $"project: unknown clause :{word.Name}", "Unknown clause",
                    $"project has no :{word.Name} clause",
                    Suggest.DidYouMean(near) ?? "Its clauses are :lispish, :packages, :main and :language.",
                    at => FixEdits.Renames(at, ":" + word.Name, near));
            }

            if (!found.TryAdd(word.Name, clause))
                throw Refuse(clause, $"project: :{word.Name} is written twice", "Clause written twice",
                    $"a second :{word.Name}",
                    word.Name == "packages"
                        ? "List every package in one :packages, as in (:packages (\"A\" \"1.0\") (\"B\" \"2.0\"))."
                        : $"Keep one :{word.Name}.",
                    other: new Label(found[word.Name].Position, $"the first :{word.Name}"));
        }

        var name = ((Symbol)items[0]).ToSyntax();
        if (asked is not var (requires, written))
            throw Refuse(form.First, "project: there is no :lispish clause", "Missing version",
                "this project does not say which Lispish it needs",
                $"Add (:lispish \"{Today}\") to the project.");
        if (!found.TryGetValue("main", out var main))
            throw Refuse(form.First, "project: there is no :main clause", "Missing main file",
                "this project does not say which file to run",
                "Add the file to run, as in (:main \"app.lsp\").");

        var language = found.GetValueOrDefault("language");
        if (language is not null && met && LanguageClause.Wrong(language, inProject: true) is { } wrong) throw wrong;

        var packages = found.GetValueOrDefault("packages");
        var path = MainFile(main, file, needsMain);
        return new Project(name, requires, packages is null ? [] : ReadPackages(packages), path)
        {
            Strict = language is null ? null : LanguageClause.Strict(language), File = file, RequiresWritten = written, MainWritten = (StringValue)main[1], PackagesClause = packages,
            Form = form.First
        };
    }

    /// <summary>What is said of (:strict), which (:language ...) replaced.</summary>
    internal static EvalException RetiredStrict(List clause) =>
        Refuse(clause, $"project: :strict is no longer a clause; write {RetiredStrictReplacement}", "Old clause",
            $"this is written {RetiredStrictReplacement}", "Write it as:",
            at => FixEdits.Rewrite(at, clause,
                new List([new KeywordValue("language"), new KeywordValue("types"), new KeywordValue("strict")]),
                "Write it with :language", Confidence.Certain) is { } fix ? [fix] : []);

    internal const string RetiredStrictReplacement = "(:language :types :strict)";

    private static string Today => VersionRequirement.ForNewProject(LispishVersion.Current);

    private static (VersionRequirement, StringValue) Version(List clause)
    {
        if (clause is not { Count: 2 })
            throw Refuse(clause, $"project: :lispish takes one version, as in (:lispish \"{Today}\")", "Wrong version clause",
                clause.Count == 1 ? "no version is given" : "more than one version is given",
                $"Give the earliest version that runs the project, as in (:lispish \"{Today}\").");

        var written = clause[1];
        if (written is not StringValue text || VersionRequirement.Parse(text.Value) is not { } requires)
        {
            // As it is in the file: read as a number, 0.10 is 0.1.
            var code = AsWritten(written);
            throw Refuse(written, $"project: {code} is not a version of Lispish", "Not a version",
                written is StringValue ? "this is not a version" : "a version is written as a string",
                $"Write a version as a string, such as \"{Today}\" or \"{LispishVersion.Current}\".",
                at => VersionRequirement.Parse(code) is not null ? Offer(Fix.Replace(at, $"\"{code}\"")) : []);
        }

        return (requires, text);
    }

    private static string AsWritten(SExprBase expression) =>
        SourceStore.TextFrom(expression.Position) is var (source, from)
        && Parser.EndOfExpression(source, from) is { } to
            ? source.Text[from..to]
            : expression.ToSyntax();

    private static void RequireRuntime(VersionRequirement requires, StringValue written)
    {
        if (requires.IsMetBy(LispishVersion.Current)) return;

        var range = $"{requires.Written} or later (below {requires.Limit})";
        // Later than what is running, rather than before a change that may break it.
        if (requires.IsAfter(LispishVersion.Current))
            throw Refuse(written,
                $"project: this project needs Lispish {range}, but this is Lispish {LispishVersion.Current}",
                "This Lispish is too old for the project", $"the project needs Lispish {requires.Written}",
                $"Install Lispish {requires.Written} or later, below {requires.Limit}. dotnet tool update --global lispish "
                + "gets the latest release, and lispish-web is updated the same way.",
                text: $"The project needs Lispish {range}, and this is Lispish {LispishVersion.Current}.");
        throw Refuse(written,
            $"project: this project is for Lispish {range}, but this is Lispish {LispishVersion.Current}",
            "The project is for an earlier Lispish", $"this asks for a version below {requires.Limit}",
            $"A later version may change what a program does. Run the project with Lispish {requires.Written}, "
            + "or try it with this one and then ask for this one:",
            at => Offer(Fix.Replace(at, $"\"{Today}\"", null, Confidence.Suggestion)),
            text: $"The project is for Lispish {range}, and this is Lispish {LispishVersion.Current}.");
    }

    private static IReadOnlyList<Fix> Offer(Fix? fix) => fix is null ? [] : [fix];

    private static List<PackageReference> ReadPackages(List clause)
    {
        var packages = new List<PackageReference>();
        var first = new Dictionary<string, SExprBase>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in clause.Rest)
        {
            if (item is not List { Count: 2 } entry
                || entry[0] is not StringValue { Value.Length: > 0 } id
                || entry[1] is not StringValue { Value.Length: > 0 } version)
                throw Refuse(item, $"project: a package is written (\"id\" \"version\"), not {item.ToSyntax()}",
                    "Not a package", "this is not an id and a version",
                    "Write each package as a list of two strings, as in (:packages (\"Newtonsoft.Json\" \"13.0.3\")).");
            if (!Lispish.Packages.IsVersion(version.Value))
                throw Refuse(version, $"project: {version.ToSyntax()} is not a version", "Not a version",
                    $"{version.ToSyntax()} is not a version", Lispish.Packages.VersionHint);
            if (!first.TryAdd(id.Value, entry))
                throw Refuse(entry, $"project: the package {id.Value} is listed twice", "Package listed twice",
                    $"{id.Value} again", "Keep one of them.",
                    other: new Label(first[id.Value].Position, "listed here first"));
            packages.Add(new PackageReference(id, version));
        }

        return packages;
    }

    private static string MainFile(List clause, string project, bool needed)
    {
        if (clause is not { Count: 2 } || clause[1] is not StringValue { Value.Length: > 0 } path)
            throw Refuse(clause.Count == 2 ? clause[1] : clause, "project: :main takes one file, as in (:main \"app.lsp\")",
                "Wrong main clause", "this is not one path",
                "Give the file to run as a string, as in (:main \"src/app.lsp\").");
        if (Path.IsPathRooted(path.Value))
            throw Refuse(path, $"project: :main is relative to the folder of {FileName}, and {path.ToSyntax()} is not",
                "Path is not relative", "this is a full path",
                $"Write the path from the folder that holds {FileName}, as in (:main \"src/app.lsp\").");

        var folder = Path.GetDirectoryName(project)!;
        var main = Path.GetFullPath(path.Value, folder);
        if (main == project)
            throw Refuse(path, $"project: :main cannot be {FileName} itself", "Project runs itself",
                "this is the project file", "Name the file that holds the program, as in (:main \"app.lsp\").");
        if (System.IO.File.Exists(main)) return OnDisk(main);
        if (!needed) return main;

        var beside = Directory.Exists(Path.GetDirectoryName(main))
            ? Directory.GetFiles(Path.GetDirectoryName(main)!, "*.lsp").Select(f => Path.GetRelativePath(folder, f))
                .Where(f => f != FileName).Select(f => f.Replace('\\', '/')).ToArray()
            : [];
        var near = Suggest.Similar(path.Value, beside);
        throw Refuse(path, $"project: there is no file {path.ToSyntax()}", "Main file not found",
            Directory.Exists(main) ? "this is a folder" : "there is no such file",
            Suggest.DidYouMean(near) ?? $"The path is from the folder that holds {FileName}. Name a .lsp file there.",
            at => [.. near.Select(n => Fix.Replace(
                at, $"\"{n}\"", null, near.Count == 1 ? Confidence.Likely : Confidence.Suggestion)).OfType<Fix>()]);
    }

    /// <summary>
    /// Loads the listed packages together: those that lispish restore put in the project's folder, where they are still
    /// what the project asks for, and otherwise restored now.
    /// </summary>
    public void LoadPackages()
    {
        if (Packages.Count == 0) return;
        PackageException failed;
        string? stale = null;
        try
        {
            var lockFile = Lispish.Restore.LockFile(this);
            (var main, stale) = Lispish.Restore.Find(this);
            if (main is not null)
                Lispish.Packages.AddRestored(main, Listed);
            else
                Lispish.Packages.Add(Listed, Folder, System.IO.File.Exists(lockFile) ? lockFile : null);
            return;
        }
        catch (PackageException e)
        {
            failed = e;
        }

        var (reason, hint) = failed.NeedsSdk
            ? ($"{stale}, and there is no .NET SDK here to restore them",
                "Run lispish restore where the .NET SDK is installed, and copy the project folder here with "
                + $"{Lispish.Restore.LockName} and .lispish.")
            : (failed.Reason, failed.Hint);
        // Thrown outside the catch, so that this is where it is seen to be raised from.
        throw Refused(failed, reason, hint);
    }

    /// <summary>
    /// Restores the listed packages into the project's folder and writes its lock file. Returns how many the lock file
    /// holds.
    /// </summary>
    /// <param name="locked">Whether to fail where the lock file would have to change.</param>
    public int Restore(bool locked)
    {
        var lockFile = Lispish.Restore.LockFile(this);
        if (locked && Packages.Count > 0 && !System.IO.File.Exists(lockFile))
            throw Refuse(PackagesClause!, $"restore: there is no {Lispish.Restore.LockName} to keep to", "No lock file",
                $"there is no {Lispish.Restore.LockName} to keep to",
                "Run lispish restore without --locked, and commit the file that it writes.");
        // With nothing listed, restoring would remove the lock file.
        if (locked && Packages.Count == 0 && System.IO.File.Exists(lockFile))
            throw OutOfDate($"the project lists no packages, and {Lispish.Restore.LockName} no longer matches :packages",
                "Run lispish restore without --locked to remove it, and commit that.");
        PackageException failed;
        try
        {
            return Lispish.Restore.Write(this, locked);
        }
        catch (PackageException e)
        {
            failed = e;
        }

        // NU1004 is what NuGet says where locked mode would have to change the lock file.
        if (locked && failed.Reason.Contains("NU1004", StringComparison.Ordinal))
        {
            const string Update = "Run lispish restore without --locked to update it, and commit it.";
            var framework = Lispish.Packages.Framework;
            if (!Lispish.Restore.LockedFor(lockFile).Contains(framework))
                throw OutOfDate($"{Lispish.Restore.LockName} was not made for {framework}, which this Lispish runs on",
                    "Run lispish restore without --locked with the same release of Lispish that restores here, "
                    + "and commit the lock file.", cause: failed);
            // The first sentence of what NuGet says; the rest is about MSBuild's properties.
            var said = failed.Reason.Split("NU1004: ")[^1].Split("The packages lock file")[0].Trim();
            throw OutOfDate($"{Lispish.Restore.LockName} no longer matches :packages", Update, said, failed);
        }

        throw Refuse(PackagesClause!, failed.Message, "Packages could not be restored", failed.Reason,
            failed.NeedsSdk ? "Install the .NET SDK, or make sure that dotnet is on the PATH." : failed.Hint,
            cause: failed);
    }

    private EvalException OutOfDate(string reason, string hint, string? said = null, Exception? cause = null) =>
        Refuse(PackagesClause ?? Form, $"restore: {reason}", "Lock file out of date", reason, hint, cause: cause,
            text: said);

    private static EvalException Refuse(
        SExprBase at, string message, string title, string label, string? hint,
        Func<SourcePosition, IReadOnlyList<Fix>>? fixes = null, Label? other = null, Exception? cause = null,
        string? text = null, int length = 0) =>
        new(message, at.Position, cause)
        {
            Explain = where => new Diagnostic(title)
            {
                Primary = new Label(where, label) { Length = length },
                Secondary = other is null ? [] : [other],
                Text = text,
                Hint = hint,
                Fixes = fixes?.Invoke(where) ?? []
            }
        };
}
