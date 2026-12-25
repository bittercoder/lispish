using System.Text;
using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>
/// <c>lispish upgrade</c>: changes the version that a project.lsp asks for, leaving the rest of it as it is written,
/// restores the project's packages so that the lock file is current, and says which other files name the old version.
/// </summary>
internal static partial class Upgrade
{
    /// <summary>Returns the exit code.</summary>
    /// <param name="to">The version to ask for, or null for the major and minor numbers of the one that is running.</param>
    public static int Run(string path, string? to, TextWriter output, TextWriter errors, bool color = false)
    {
        try
        {
            if (Project.Find(path) is not { } file)
                throw Refused($"upgrade: there is no {Project.FileName} at {path}", "No project to upgrade",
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

            output.WriteLine("Next: lispish check, then lispish test.");
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    private static string Target(string? to)
    {
        var running = LispishVersion.Current;
        if (to is null) return VersionRequirement.ForNewProject(running);
        if (VersionRequirement.Parse(to) is not { } asked)
            throw Refused($"upgrade: {to} is not a version of Lispish", "Not a version",
                $"Give a version such as --to {VersionRequirement.ForNewProject(running)}.");
        return asked.IsMetBy(running)
            ? to
            : throw Refused($"upgrade: this is Lispish {running}, which cannot run a project for Lispish {to}",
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
            ? project.OfType<List>()
                .Where(c => c is { Count: 2, First: KeywordValue { Name: "lispish" } })
                .Select(c => c[1]).OfType<StringValue>().FirstOrDefault()
            : null;
        // Without one it is not a project, which reading it says.
        return (text, written ?? Project.Read(file, needsMain: false).RequiresWritten);
    }

    private static string Changed(string text, StringValue written, string target)
    {
        var from = Fix.OffsetOf(text, written.Position)!.Value;
        var to = Parser.EndOfExpression(text, from)!.Value;
        return text[..from] + $"\"{target}\"" + text[to..];
    }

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

    private static IEnumerable<string> Containers(string folder) =>
        Directory.GetFiles(folder)
            .Where(f => Path.GetFileName(f) is var name
                        && (name.Contains("Dockerfile", StringComparison.OrdinalIgnoreCase)
                            || name.EndsWith(".yml", StringComparison.Ordinal) || name.EndsWith(".yaml", StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal)
            .Concat(Directory.GetDirectories(folder)
                .Where(d => Path.GetFileName(d) is var name
                            && (name == ".github" || !name.StartsWith('.') && name is not ("bin" or "obj" or "node_modules")))
                .Order(StringComparer.Ordinal)
                .SelectMany(Containers));

    private static EvalException Refused(string message, string title, string hint) =>
        new(message, default) { Explain = _ => new Diagnostic(title) { Text = message, Hint = hint } };

    [GeneratedRegex(@"(?<image>ghcr\.io/bittercoder/lispish(-web)?):(?<tag>[0-9][0-9A-Za-z.\-]*)")]
    private static partial Regex Image();
}
