namespace Lispish;

/// <summary>
/// What a project.lsp says: the version of Lispish it needs, the NuGet packages it uses and the file to run. It is read
/// by the reader and never evaluated.
/// </summary>
internal sealed record Project(
    string Name, VersionRequirement Requires, IReadOnlyList<(string Id, string Version)> Packages, string Main)
{
    public const string FileName = "project.lsp";

    private const string Shape = "(project name (:lispish \"0.1\") (:main \"app.lsp\"))";

    private static readonly string[] Clauses = ["lispish", "packages", "main"];

    /// <summary>The project file, as a full path.</summary>
    public required string File { get; init; }

    // Where the :packages clause is, for an error in loading them.
    private SExprBase? PackagesClause { get; init; }

    /// <summary>The project file that a path stands for: a folder that holds one, or one by name. Otherwise null.</summary>
    public static string? Find(string path)
    {
        if (Directory.Exists(path)) path = Path.Combine(path, FileName);
        else if (Path.GetFileName(path) != FileName) return null;
        return System.IO.File.Exists(path) ? Path.GetFullPath(path) : null;
    }

    /// <summary>Reads a project and loads its packages, ready for its main file to be run.</summary>
    public static Project Open(string file)
    {
        var project = Read(file);
        project.LoadPackages();
        return project;
    }

    /// <summary>Reads and checks a project file, loading and running nothing.</summary>
    /// <exception cref="EvalException">The file is wrong, or needs another version of Lispish.</exception>
    public static Project Read(string file)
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

        var items = form.ToArray()[1..];
        var named = items is [Symbol, ..];
        var clauses = items.Skip(named ? 1 : 0).ToArray();

        // Before anything else is looked at: a project for a newer Lispish may be written in ways this one does not know.
        var asked = clauses.Where(c => Is(c, "lispish")).Select(c => (List)c).FirstOrDefault();
        var requires = asked is null ? null : Version(asked);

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
            if (!Clauses.Contains(word.Name))
                throw Refuse(word, $"project: unknown clause :{word.Name}", "Unknown clause",
                    $"project has no :{word.Name} clause",
                    Suggest.DidYouMean([.. Suggest.Similar(word.Name, Clauses).Select(n => ":" + n)])
                        ?? "Its clauses are :lispish, :packages and :main.",
                    at => FixEdits.Renames(at, ":" + word.Name,
                        [.. Suggest.Similar(word.Name, Clauses).Select(n => ":" + n)]));
            if (!found.TryAdd(word.Name, clause))
                throw Refuse(clause, $"project: :{word.Name} is written twice", "Clause written twice",
                    $"a second :{word.Name}",
                    word.Name == "packages"
                        ? "List every package in one :packages, as in (:packages (\"A\" \"1.0\") (\"B\" \"2.0\"))."
                        : $"Keep one :{word.Name}.",
                    other: new Label(found[word.Name].Position, $"the first :{word.Name}"));
        }

        var name = ((Symbol)items[0]).ToSyntax();
        if (requires is null)
            throw Refuse(form.First, "project: there is no :lispish clause", "Missing version",
                "this project does not say which Lispish it needs",
                $"Add (:lispish \"{Running}\") to the project.");
        if (!found.TryGetValue("main", out var main))
            throw Refuse(form.First, "project: there is no :main clause", "Missing main file",
                "this project does not say which file to run",
                "Add the file to run, as in (:main \"app.lsp\").");

        var packages = found.GetValueOrDefault("packages");
        return new Project(name, requires, packages is null ? [] : ReadPackages(packages), MainFile(main, file))
        {
            File = file, PackagesClause = packages
        };
    }

    private static bool Is(SExprBase clause, string word) =>
        clause is List { IsEmpty: false, First: KeywordValue keyword } && keyword.Name == word;

    // The major and minor numbers of the Lispish that is running, which is what a project written now asks for.
    private static string Running =>
        LispishVersion.Current.Contains('-')
            ? LispishVersion.Current
            : LispishVersion.Current[..LispishVersion.Current.LastIndexOf('.')];

    private static VersionRequirement Version(List clause)
    {
        if (clause is not { Count: 2 })
            throw Refuse(clause, "project: :lispish takes one version, as in (:lispish \"0.1\")", "Wrong version clause",
                clause.Count == 1 ? "no version is given" : "more than one version is given",
                $"Give the earliest version that runs the project, as in (:lispish \"{Running}\").");

        var written = clause[1];
        if (written is not StringValue text || VersionRequirement.Parse(text.Value) is not { } requires)
            throw Refuse(written, $"project: {written.ToSyntax()} is not a version of Lispish", "Not a version",
                written is StringValue ? "this is not a version" : "a version is written as a string",
                $"Write a version as a string, such as \"{Running}\" or \"{LispishVersion.Current}\".",
                at => VersionRequirement.Parse(written.ToSyntax()) is not null
                    ? Offer(Fix.Replace(at, $"\"{written.ToSyntax()}\""))
                    : []);

        if (requires.IsMetBy(LispishVersion.Current)) return requires;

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
            at => Offer(Fix.Replace(at, $"\"{Running}\"", confidence: Confidence.Suggestion)),
            text: $"The project is for Lispish {range}, and this is Lispish {LispishVersion.Current}.");
    }

    private static IReadOnlyList<Fix> Offer(Fix? fix) => fix is null ? [] : [fix];

    private static List<(string Id, string Version)> ReadPackages(List clause)
    {
        var packages = new List<(string Id, string Version)>();
        var first = new Dictionary<string, SExprBase>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in clause.Rest)
        {
            if (item is not List { Count: 2 } entry
                || entry[0] is not StringValue { Value.Length: > 0 } id
                || entry[1] is not StringValue { Value.Length: > 0 } version)
                throw Refuse(item, $"project: a package is written (\"id\" \"version\"), not {item.ToSyntax()}",
                    "Not a package", "this is not an id and a version",
                    "Write each package as a list of two strings, as in (:packages (\"Newtonsoft.Json\" \"13.0.3\")).");
            // The same test as the package form makes.
            if (!version.Value.Any(c => char.IsAsciiDigit(c) || c == '*'))
                throw Refuse(version, $"project: {version.ToSyntax()} is not a version", "Not a version",
                    $"{version.ToSyntax()} is not a version", "Write a version as NuGet has it, such as \"13.0.3\".");
            if (!first.TryAdd(id.Value, entry))
                throw Refuse(entry, $"project: the package {id.Value} is listed twice", "Package listed twice",
                    $"{id.Value} again", "Keep one of them.",
                    other: new Label(first[id.Value].Position, "listed here first"));
            packages.Add((id.Value, version.Value));
        }

        return packages;
    }

    private static string MainFile(List clause, string project)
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
        if (System.IO.File.Exists(main)) return main;

        var beside = Directory.Exists(Path.GetDirectoryName(main))
            ? Directory.GetFiles(Path.GetDirectoryName(main)!, "*.lsp").Select(f => Path.GetRelativePath(folder, f))
                .Where(f => f != FileName).Select(f => f.Replace('\\', '/')).ToArray()
            : [];
        var near = Suggest.Similar(path.Value, beside);
        throw Refuse(path, $"project: there is no file {path.ToSyntax()}", "Main file not found",
            Directory.Exists(main) ? "this is a folder" : "there is no such file",
            Suggest.DidYouMean(near) ?? $"The path is from the folder that holds {FileName}. Name a .lsp file there.",
            at => FixEdits.Renames(at, path.ToSyntax(), [.. near.Select(n => $"\"{n}\"")]));
    }

    /// <summary>Loads the listed packages together.</summary>
    public void LoadPackages()
    {
        if (Packages.Count == 0) return;
        EvalException failed;
        try
        {
            Lispish.Packages.Add(Packages, Path.GetDirectoryName(File)!);
            return;
        }
        catch (EvalException e)
        {
            failed = e;
        }

        // Thrown outside the catch, so that this is where it is seen to be raised from.
        throw Refuse(PackagesClause!, failed.Detail, "Packages could not be loaded", failed.Detail["package: ".Length..],
            "Check each id and version, and that nuget.config names the source that has them.", cause: failed);
    }

    private static EvalException Refuse(
        SExprBase at, string message, string title, string label, string hint,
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
