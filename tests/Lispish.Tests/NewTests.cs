namespace Lispish.Tests;

/// <summary><c>lispish new</c>: a project that works as it is made.</summary>
public sealed class NewTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private string At(string name) => Path.Combine(_folder.Path, name);

    private (int Code, string Output, string Errors) New(string kind, string name)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.New.Run(kind, At(name), output, errors);
        string Said(StringWriter writer) => writer.ToString().ReplaceLineEndings("\n")
            .Replace("/private" + _folder.Path + "/", "").Replace(_folder.Path + Path.DirectorySeparatorChar, "").Trim();
        return (code, Said(output), Said(errors));
    }

    private static string Version => VersionRequirement.ForNewProject(LispishVersion.Current);

    [Theory]
    [InlineData("console", "lispish")]
    [InlineData("web", "lispish-web")]
    public void Makes_the_files_of_a_project(string kind, string tool)
    {
        var (code, output, errors) = New(kind, "shop");

        Assert.Equal((0, ""), (code, errors));
        Assert.StartsWith($"Made a {kind} project in shop.", output);
        Assert.Equal(
            [".dockerignore", ".gitignore", "Dockerfile", "README.md", "project.lsp", "src/app.lsp",
                "src/greeting.lsp", "tests/greeting.lsp"],
            Directory.GetFiles(At("shop"), "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(At("shop"), f).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Contains($"(:lispish \"{Version}\")", File.ReadAllText(At("shop/project.lsp")));
        var dockerfile = File.ReadAllText(At("shop/Dockerfile"));
        Assert.Contains($"ghcr.io/bittercoder/lispish:{Version}", dockerfile);
        Assert.Equal(kind == "web", dockerfile.Contains($"ghcr.io/bittercoder/lispish-web:{Version}"));
        Assert.Contains($"{tool} check", File.ReadAllText(At("shop/README.md")));
    }

    [Theory]
    [InlineData("console")]
    [InlineData("web")]
    public void A_new_project_checks_and_passes_its_tests(string kind)
    {
        Assert.Equal(0, New(kind, "shop").Code);
        var (output, errors) = (new StringWriter(), new StringWriter());

        Assert.Equal(0, Check.Run(At("shop"), output, errors));
        Assert.Equal(0, Testing.Run(At("shop"), output, errors));

        Assert.Equal("", errors.ToString());
        Assert.Equal($"Checked 3 files: no problems.\n1 test passed.\n", output.ToString().ReplaceLineEndings("\n"));
    }

    // In a process of its own, as what it writes goes to the console, which every test shares.
    [Fact]
    public void A_new_console_project_runs()
    {
        New("console", "shop");
        var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        var start = new System.Diagnostics.ProcessStartInfo(
            host, [Path.Combine(AppContext.BaseDirectory, "Lispish.dll"), At("shop"), "Ada"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        Assert.Equal((0, "Hello, Ada!", ""), Feed.Finish(System.Diagnostics.Process.Start(start)!));
    }

    [Fact]
    public void Files_that_are_there_are_kept_and_nothing_is_made()
    {
        _folder.Write("shop/README.md", "mine");

        var (code, output, errors) = New("console", "shop");

        Assert.Equal((1, ""), (code, output));
        Assert.Contains("error: Files already there", errors);
        Assert.Contains("README.md", errors);
        Assert.Equal("mine", File.ReadAllText(At("shop/README.md")));
        Assert.Single(Directory.GetFileSystemEntries(At("shop")));
    }

    [Fact]
    public void A_folder_with_other_files_takes_a_project()
    {
        _folder.Write("shop/LICENSE", "mine");

        Assert.Equal(0, New("console", "shop").Code);
    }

    [Theory]
    [InlineData("desktop", "shop", "Unknown kind of project")]
    [InlineData("console", "my shop", "Not a project name")]
    [InlineData("console", "1st", "Not a project name")]
    public void What_cannot_be_made_is_refused(string kind, string name, string title)
    {
        var (code, _, errors) = New(kind, name);

        Assert.Equal(1, code);
        Assert.Contains("error: " + title, errors);
        Assert.False(Directory.Exists(At(name)));
    }
}
