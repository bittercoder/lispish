using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Lispish.LanguageServer;

namespace Lispish;

/// <summary>
/// <c>lispish upgrade</c>: changes the version that a project.lsp asks for, leaving the rest of it as it is written,
/// restores the project's packages so that the lock file is current, and says which other files name the old version.
/// In a library's folder it changes what the .csproj says of Lispish.
/// </summary>
internal static partial class Upgrade
{
    /// <summary>Returns the exit code.</summary>
    /// <param name="to">The version to ask for, or null for the major and minor numbers of the one that is running.</param>
    /// <param name="running">The version that is running, which a test may give.</param>
    public static int Run(string path, string? to, TextWriter output, TextWriter errors, bool color = false,
        string? running = null)
    {
        try
        {
            if (Project.Find(path) is null && Library.Find(path, "upgrade") is { } library)
                return UpgradeLibrary(library, Target(to, running), output);
            if (Project.Find(path) is not { } file)
                throw EvalException.CommandLine($"upgrade: there is no {Project.FileName} at {path}", "No project to upgrade",
                    "Run lispish upgrade in the folder of a project, or name that folder.");
            var target = Target(to, running);

            var bytes = File.ReadAllBytes(file);
            var (text, written) = Read(file);
            var changed = written.Value == target ? text : Changed(text, written, target);
            var (modern, rewritten) = WithoutStrictClause(changed);
            // 0.9 made strict mode the default.
            var loose = Crosses(written.Value, target, 0, 9) ? WithLooseTypes(modern) : null;
            modern = loose ?? modern;
            if (modern != text) Folders.Rewrite(file, modern);

            int? locked = null;
            try
            {
                var project = Project.Read(file, needsMain: false);
                project.RequireRuntime();
                if (project.Packages.Count > 0 || File.Exists(Restore.LockFile(project)))
                    locked = project.Restore(locked: false);
            }
            catch
            {
                // Nothing is left half done.
                File.WriteAllBytes(file, bytes);
                throw;
            }

            output.WriteLine(written.Value == target
                ? $"{Project.FileName} already asks for Lispish {target}."
                : $"{Project.FileName}: (:lispish \"{written.Value}\") is now (:lispish \"{target}\").");
            if (rewritten)
                output.WriteLine($"{Project.FileName}: (:strict) is now {Project.RetiredStrictReplacement}.");
            if (loose is not null)
                output.WriteLine($"{Project.FileName}: added {LooseClause}, so that check and editors report what they did "
                                 + "before. Remove it to use strict mode.");
            if (locked > 0)
                output.WriteLine($"Restored {Suggest.Plural(locked.Value, "package")}, and {Restore.LockName} is current.");
            var others = Images(Path.GetDirectoryName(file)!, target).ToList();
            if (others.Count > 0)
            {
                output.WriteLine("Change these too:");
                foreach (var other in others) output.WriteLine("  " + other);
            }

            WriteNotes(output, [(written.Value, target)]);

            // Version 0.1 had no lispish test, so what a project from then keeps in tests/ is often a script.
            if (Testing.FilesIn(Path.GetDirectoryName(file)!) is { Count: > 0 } sources
                && !sources.Any(Testing.HasTest))
                output.WriteLine($"lispish test runs only what is in a deftest, and no file in {Testing.Folder}/ has one. "
                                 + Testing.HowToWrite);
            output.WriteLine("Next: lispish check, then lispish test.");
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    // (:strict) written as (:language ...), which replaced it, with the rest of the text as it was.
    private static (string Text, bool Rewritten) WithoutStrictClause(string text)
    {
        var index = new TextIndex(text);
        var clause = SourceReading.ReadAll(text) is [List { IsEmpty: false } project, ..]
            ? project.Rest.OfType<List>().FirstOrDefault(c => c is { Count: 1, First: KeywordValue { Name: "strict" } })
            : null;
        if (clause is null) return (text, false);
        var start = index.Offset(clause.Position);
        return Parser.EndOfExpression(text, start) is { } end
            ? (text[..start] + Project.RetiredStrictReplacement + text[end..], true)
            : (text, false);
    }

    internal const string LooseClause = "(:language :types :loose)";

    // Whether an upgrade goes from before a release to it or past it.
    private static bool Crosses(string from, string to, int major, int minor) =>
        VersionRequirement.Parse(from)?.IsBefore(major, minor) == true
        && VersionRequirement.Parse(to)?.IsBefore(major, minor) == false;

    // The text with the clause after the last one of the project; null where the project already says how it is judged.
    private static string? WithLooseTypes(string text)
    {
        if (SourceReading.ReadAll(text) is not [List { IsEmpty: false } project, ..]
            || project.Rest.OfType<List>().ToList() is not { Count: > 0 } clauses
            || clauses.Any(c => c is { IsEmpty: false, First: KeywordValue { Name: "language" } }))
            return null;
        var index = new TextIndex(text);
        if (Parser.EndOfExpression(text, index.Offset(clauses[^1].Position)) is not { } end) return null;
        // A comment on the last clause's line stays with it.
        var newline = text.IndexOf('\n', end);
        if (newline >= 0 && text[end..newline].TrimStart().StartsWith(';'))
            end = text[newline - 1] == '\r' ? newline - 1 : newline;
        var ending = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return text[..end] + ending + "  " + LooseClause + text[end..];
    }

    private static int UpgradeLibrary(Library library, string target, TextWriter output)
    {
        var (changes, others) = (new List<string>(), new List<string>());
        var moved = new List<(string From, string To)>();
        foreach (var file in library.ReadBy())
        {
            var text = File.ReadAllText(file);
            if (Parsed(text) is not { } project) continue;
            var name = Path.GetRelativePath(library.Folder, file).Replace('\\', '/');
            var edits = new List<(int From, int Length, string To)>();
            foreach (var (what, to, written) in Versions(project, target))
            {
                if (written is null) others.Add($"{name}: {what} has no version here");
                else if (Span(text, written) is not var (from, length)) others.Add($"{name}: {what} cannot be read");
                else if (text.Substring(from, length) is var old && old.Contains('$'))
                    others.Add($"{name}: {what} is written {old}");
                else if (old == to) continue;
                else
                {
                    moved.Add((old, to));
                    // Only the library's own file is written, as the others may say it for more than this library.
                    if (file != library.Csproj)
                    {
                        others.Add($"{name}: {what} {old}");
                        continue;
                    }

                    edits.Add((from, length, to));
                    changes.Add($"{name}: {what} {old} is now {to}.");
                }
            }

            foreach (var (from, length, to) in edits.OrderByDescending(e => e.From))
                text = text[..from] + to + text[(from + length)..];
            var wanted = file == library.Csproj && moved.Any(m => Crosses(m.From, m.To, 0, 9))
                         && Parsed(text) is { } edited && Library.LanguageOf(edited) is null;
            var loose = wanted ? WithLooseMetadata(text) : null;
            if (wanted && loose is null)
                others.Add($"{name}: add {Library.LooseMetadata} to keep strict mode off");
            if (loose is not null)
            {
                text = loose;
                changes.Add($"{name}: added {Library.LooseMetadata}, so that check and editors report what they did "
                            + "before. Remove it to use strict mode.");
            }

            if (edits.Count > 0 || loose is not null) Folders.Rewrite(file, text);
        }

        foreach (var change in changes) output.WriteLine(change);
        if (changes.Count + others.Count == 0)
            output.WriteLine($"{Path.GetFileName(library.Csproj)} already asks for Lispish {target}.");
        if (others.Count > 0)
        {
            output.WriteLine("Change these too:");
            foreach (var other in others) output.WriteLine("  " + other);
        }

        WriteNotes(output, moved);
        output.WriteLine("Next: lispish test, then lispish pack.");
        return 0;
    }

    // The text with the setting on the line after the element that marks the library; null where its end is not found.
    private static string? WithLooseMetadata(string text)
    {
        var marker = Parsed(text)?.Descendants().FirstOrDefault(x =>
            x.Name.LocalName == "AssemblyMetadata" && (string?)x.Attribute("Include") == "Lispish");
        if (marker is null) return null;
        var (line, name) = Place(text, marker);
        // The < is before the name.
        var start = name - 1;
        var tag = Tag().Match(text, start);
        if (!tag.Success) return null;
        var end = tag.Index + tag.Length;
        if (!tag.Value.EndsWith("/>", StringComparison.Ordinal))
        {
            const string Closing = "</AssemblyMetadata>";
            var closed = text.IndexOf(Closing, end, StringComparison.Ordinal);
            if (closed < 0) return null;
            end = closed + Closing.Length;
        }

        var indent = text[line..(line + text[line..start].TakeWhile(c => c is ' ' or '\t').Count())];
        var ending = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return text.Insert(end, ending + indent + Library.LooseMetadata);
    }

    // A start tag, whose attributes may hold a >.
    [GeneratedRegex("""\G<(?:[^<>"']|"[^"]*"|'[^']*')*>""")]
    private static partial Regex Tag();

    // What check cannot find is said here, as it would change what a program does without an error, or stop it as it runs.
    private const string SyntaxChange =
        """
        The syntax changed in Lispish 0.6: def, defn and fn replace define and lambda, and names are bound in [ ].
        lispish check shows what to write, but it can't find every change. A comma is now whitespace, so unquote with ~
        and ~@. #(...) is now a function, so write a vector as [...].
        See https://lispish.bittercoder.net/upgrading.html#from-05
        """;

    private const string BreakingChanges08 =
        """
        Lispish 0.8 can stop a program that ran before: a condition has to be true or false, a record field is read with
        (:title b) and not book-title, and the Common Lisp module is gone. lispish check doesn't find everything, such as
        a condition whose value isn't known until it runs, a use of book-title, or a , used to unquote, which is now
        whitespace.
        See https://lispish.bittercoder.net/upgrading.html#from-07
        """;

    private const string StrictByDefault09 =
        """
        Lispish 0.9 makes strict mode the default: lispish check and editors also report what they can't tell, such as a
        value of unknown type. Programs run the same. To keep a script as it was, write (language :types :loose) at the
        top of it.
        See https://lispish.bittercoder.net/upgrading.html#from-08
        """;

    // Oldest first, which is the order they are read in.
    private static readonly (int Major, int Minor, string Note)[] Notes =
        [(0, 6, SyntaxChange), (0, 8, BreakingChanges08), (0, 9, StrictByDefault09)];

    private static void WriteNotes(TextWriter output, IReadOnlyCollection<(string From, string To)> moved)
    {
        foreach (var (major, minor, note) in Notes)
            if (moved.Any(m => Crosses(m.From, m.To, major, minor)))
                output.WriteLine(note);
    }

    private static XDocument? Parsed(string text)
    {
        try
        {
            return XDocument.Parse(text, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    // Each place that names a version of Lispish, with the version it is to name; null where it has none.
    private static IEnumerable<(string What, string To, XObject? Written)> Versions(XDocument project, string target)
    {
        foreach (var element in project.Descendants())
        {
            var included = (string?)element.Attribute("Include");
            XObject? Valued(string name) =>
                (XObject?)element.Attribute(name) ?? element.Elements().FirstOrDefault(x => x.Name.LocalName == name);

            if (element.Name.LocalName == "AssemblyMetadata" && included == "Lispish")
                yield return ("Lispish", target, Valued("Value"));
            else if (element.Name.LocalName is "PackageReference" or "PackageVersion"
                     && "lispish.abstractions".Equals(included, StringComparison.OrdinalIgnoreCase))
                yield return ("lispish.abstractions", VersionRequirement.AsPackage(target),
                    Valued("Version") ?? Valued("VersionOverride"));
        }
    }

    // Where in the text the line of an attribute or an element starts, and where its name is.
    private static (int Line, int Name) Place(string text, XObject written)
    {
        var at = (IXmlLineInfo)written;
        var line = 0;
        for (var number = 1; number < at.LineNumber; number++) line = text.IndexOf('\n', line) + 1;
        return (line, line + at.LinePosition - 1);
    }

    // Where in the text the value of an attribute or an element is, so that only it is changed.
    private static (int From, int Length)? Span(string text, XObject written)
    {
        var name = Place(text, written).Name;
        var (opens, closes) = written is XAttribute
            ? (text.IndexOfAny(['"', '\''], name), '\0')
            : (text.IndexOf('>', name), '<');
        if (opens < 0) return null;
        var end = text.IndexOf(closes == '\0' ? text[opens] : closes, opens + 1);
        if (end < 0) return null;
        var value = text[(opens + 1)..end];
        return (opens + 1 + value.Length - value.TrimStart().Length, value.Trim().Length);
    }

    private static string Target(string? to, string? given)
    {
        var running = given ?? LispishVersion.Current;
        if (to is null) return VersionRequirement.ForNewProject(running);
        if (VersionRequirement.Parse(to) is not { } asked)
            throw EvalException.CommandLine($"upgrade: {to} is not a version of Lispish", "Not a version",
                $"Give a version such as --to {VersionRequirement.ForNewProject(running)}.");
        return asked.IsMetBy(running)
            ? to
            : throw EvalException.CommandLine($"upgrade: this is Lispish {running}, which cannot run a project for Lispish {to}",
                "Version cannot be run here",
                $"Install Lispish {to} and run lispish upgrade with it. dotnet tool update --global lispish gets the latest release.");
    }

    // The text of a project.lsp, and the version in it as it is written. The project is read first, for what is wrong
    // with it to be said before anything is changed.
    private static (string Text, StringValue Written) Read(string file)
    {
        var text = File.ReadAllText(file);
        var id = SourcePosition.Intern(file, text);
        var written = Evaluator.ParseFile(file, text, id) is [List project, ..]
                      && Project.VersionClause(project) is { Count: 2 } asked
            ? asked[1] as StringValue
            : null;
        // Without one it is not a project, which reading it says, as it does what is not a version.
        return written is not null && VersionRequirement.Parse(written.Value) is not null
            ? (text, written)
            : (text, Project.Read(file, needsMain: false).RequiresWritten);
    }

    private static string Changed(string text, StringValue written, string target) =>
        Fix.Apply(text, Fix.Replace(written.Position, $"\"{target}\"")!.Edits);

    // Each image of Lispish that a Dockerfile, a compose file or a workflow in the project's folder names with a tag
    // that is not the new version's.
    private static IEnumerable<string> Images(string folder, string target)
    {
        foreach (var file in Containers(folder))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                foreach (Match image in Image().Matches(lines[i]))
                {
                    var framework = FrameworkSuffix().Match(image.Groups["tag"].Value).Value;
                    var tag = image.Groups["tag"].Value[..^framework.Length];
                    // A shorter tag, such as 1 for 1.2, moves to newer releases, and so has the new one.
                    if (target == tag || target.StartsWith(tag + ".", StringComparison.Ordinal)) continue;
                    yield return $"{Path.GetRelativePath(folder, file).Replace('\\', '/')}:{i + 1}: {image.Value} to "
                                 + $"{image.Groups["image"].Value}:{target}{framework}";
                }
        }
    }

    // The workflows are kept in .github, though a folder whose name starts with a dot mostly holds no source.
    private static IEnumerable<string> Containers(string folder) =>
        Workspace.Scan(folder, f => Path.GetFileName(f) == ".github" || ProjectFiles.IsSourceFolder(f), "*")
            .Where(f => Path.GetFileName(f) is var name
                        && (name.Contains("Dockerfile", StringComparison.OrdinalIgnoreCase)
                            || name.EndsWith(".yml", StringComparison.Ordinal) || name.EndsWith(".yaml", StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal);

    [GeneratedRegex(@"(?<image>ghcr\.io/bittercoder/lispish(-web)?):(?<tag>[0-9][0-9A-Za-z.\-]*)")]
    private static partial Regex Image();

    // As in 0.6-net10.0, the tag of an image for another .NET than the default.
    [GeneratedRegex(@"-net[0-9]+\.[0-9]+$")]
    private static partial Regex FrameworkSuffix();
}
