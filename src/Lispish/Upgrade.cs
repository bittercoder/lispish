using System.Text;
using System.Text.RegularExpressions;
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
    public static int Run(string path, string? to, TextWriter output, TextWriter errors, bool color = false)
    {
        try
        {
            if (Project.Find(path) is null && Library.Find(path, "upgrade") is { } library)
                return UpgradeLibrary(library, Target(to), output);
            if (Project.Find(path) is not { } file)
                throw EvalException.CommandLine($"upgrade: there is no {Project.FileName} at {path}", "No project to upgrade",
                    "Run lispish upgrade in the folder of a project, or name that folder.");
            var target = Target(to);

            var bytes = File.ReadAllBytes(file);
            var mark = bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble());
            var (text, written) = Read(file);
            if (written.Value != target) File.WriteAllText(file, Changed(text, written, target), new UTF8Encoding(mark));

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
            if (locked > 0)
                output.WriteLine($"Restored {Suggest.Plural(locked.Value, "package")}, and {Restore.LockName} is current.");
            var others = Images(Path.GetDirectoryName(file)!, target).ToList();
            if (others.Count > 0)
            {
                output.WriteLine("Change these too:");
                foreach (var other in others) output.WriteLine("  " + other);
            }

            // Version 0.1 had no lispish test, so what a project from then keeps in tests/ is often a script.
            var tests = Path.Combine(Path.GetDirectoryName(file)!, Testing.Folder);
            if (Directory.Exists(tests) && Check.Sources(tests) is { Count: > 0 } sources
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

    private static int UpgradeLibrary(Library library, string target, TextWriter output)
    {
        var name = Path.GetFileName(library.Csproj);
        var bytes = File.ReadAllBytes(library.Csproj);
        var mark = bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble());
        var changes = new List<string>();
        var text = Element().Replace(File.ReadAllText(library.Csproj), element =>
        {
            // What a property gives is left as it is.
            var (attribute, what, to) = element.Groups["kind"].Value == "AssemblyMetadata"
                ? ("Value", "Lispish", target)
                : ("Version", "lispish.abstractions", LispishVersion.Current);
            if (!Regex.IsMatch(element.Value, $"""\bInclude\s*=\s*"{Regex.Escape(what)}" """.TrimEnd(),
                    RegexOptions.IgnoreCase))
                return element.Value;
            return Regex.Replace(element.Value, $"""(?<=\b{attribute}\s*=\s*")[^"$]*(?=")""", written =>
            {
                if (written.Value == to) return to;
                changes.Add($"{name}: {what} {written.Value} is now {to}.");
                return to;
            });
        });

        if (changes.Count == 0)
            output.WriteLine($"{name} already asks for Lispish {target}.");
        else
        {
            File.WriteAllText(library.Csproj, text, new UTF8Encoding(mark));
            foreach (var change in changes) output.WriteLine(change);
        }

        output.WriteLine("Next: lispish test, then lispish pack.");
        return 0;
    }

    [GeneratedRegex(@"<(?<kind>AssemblyMetadata|PackageReference)\b[^>]*>")]
    private static partial Regex Element();

    private static string Target(string? to)
    {
        var running = LispishVersion.Current;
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
                    var tag = image.Groups["tag"].Value;
                    // A shorter tag, such as 1 for 1.2, moves to newer releases, and so has the new one.
                    if (target == tag || target.StartsWith(tag + ".", StringComparison.Ordinal)) continue;
                    yield return $"{Path.GetRelativePath(folder, file).Replace('\\', '/')}:{i + 1}: {image.Value} to "
                                 + $"{image.Groups["image"].Value}:{target}";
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
}
