namespace Lispish.Tests;

/// <summary>Strict mode reports nothing in the programs that the repository offers to copy.</summary>
public sealed class StrictCleanTests(Feed feed) : IClassFixture<Feed>, IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    // What an example is there to show, which is all that may be reported of it.
    private static readonly Dictionary<string, string> Shown = new(StringComparer.Ordinal)
    {
        ["examples/playground/140-errors.lsp"] = "'greting' is not defined",
        ["examples/playground/169-types-strict-mode.lsp"] = "what id returns is unknown"
    };

    public static TheoryData<string> Programs()
    {
        var root = Root();
        var data = new TheoryData<string>();
        foreach (var folder in new[] { "examples", "benchmarks" })
        foreach (var file in Directory.GetFiles(Path.Combine(root, folder), "*.lsp", SearchOption.AllDirectories)
                     .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                     .Where(f => !f.Split('/').Any(part => part is "bin" or "obj"))
                     .Order(StringComparer.Ordinal))
            data.Add(file);
        return data;
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public void A_program_of_the_repository_is_strict_clean(string program)
    {
        Assert.SkipWhen(program == "examples/unions/unions.lsp" && !RuntimeHasUnionTypes,
            "unions of .NET types need .NET 11");
        // Alone in a strict project, as the file need not say so itself.
        var name = Path.GetFileName(program);
        File.Copy(Path.Combine(Root(), program), Path.Combine(_folder.Path, name));
        File.WriteAllText(Path.Combine(_folder.Path, "project.lsp"),
            $"(project p (:lispish \"{Version}\") (:main \"{name}\") (:language :types :strict))\n");

        var reported = Look(_folder.Path);

        if (Shown.TryGetValue(program, out var expected)) Assert.Contains(expected, Assert.Single(reported));
        else Assert.Empty(reported);
    }

    [Theory]
    [InlineData("console")]
    [InlineData("web")]
    [InlineData("library")]
    public void What_lispish_new_makes_is_strict_clean(string kind)
    {
        var made = Path.Combine(_folder.Path, "shop");
        Assert.Equal(0, New.Run(kind, made, TextWriter.Null, TextWriter.Null));
        foreach (var file in Directory.GetFiles(made, "*.lsp", SearchOption.AllDirectories))
            if (Path.GetFileName(file) != "project.lsp") MakeStrict(file);

        Assert.Empty(Look(made));
    }

    // Its C# is built against the abstractions that the feed holds, and for the .NET that runs the tests.
    [PackageFact]
    public void What_lispish_new_extension_makes_is_strict_clean()
    {
        feed.AddAbstractions();
        var name = $"{feed.Id}.Strict";
        var made = Path.Combine(feed.Path, name);
        Assert.Equal(0, New.Run("extension", made, TextWriter.Null, TextWriter.Null));
        var csproj = Path.Combine(made, $"{name}.csproj");
        File.WriteAllText(csproj,
            File.ReadAllText(csproj).Replace("net10.0", $"net{System.Environment.Version.Major}.0"));
        foreach (var file in Directory.GetFiles(made, "*.lsp", SearchOption.AllDirectories)) MakeStrict(file);

        Assert.Equal((0, "Checked 2 files: no problems.", ""), feed.Lispish(name, ["check"]));
    }

    // A library has no project.lsp to say it for every file.
    private static void MakeStrict(string file)
    {
        var lines = File.ReadAllLines(file).ToList();
        var module = lines.FindIndex(l => l.StartsWith("(module ", StringComparison.Ordinal));
        lines.Insert(module + 1, "(language :types :strict)");
        File.WriteAllLines(file, lines);
    }

    private static IEnumerable<string> Look(string folder)
    {
        var errors = new StringWriter();
        var found = Check.Look(folder, errors);
        return found.Messages.Select(m => $"{m.File}: {m.Message}").ToList();
    }

    private static string Version => VersionRequirement.ForNewProject(LispishVersion.Current);

    private static readonly bool RuntimeHasUnionTypes =
        typeof(object).Assembly.GetType("System.Runtime.CompilerServices.UnionAttribute") is not null;

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
        return folder.FullName;
    }
}
