using System.Text.RegularExpressions;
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
        return (code, _folder.Said(output), _folder.Said(errors));
    }

    private static string Version => VersionRequirement.ForNewProject(LispishVersion.Current);

    private static string ImageTag => System.Environment.Version.Major == 10 ? $"{Version}-net10.0" : Version;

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
        Assert.Contains($"ghcr.io/bittercoder/lispish:{ImageTag}", dockerfile);
        Assert.Equal(kind == "web", dockerfile.Contains($"ghcr.io/bittercoder/lispish-web:{ImageTag}"));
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

        Assert.Equal((0, "Hello, Ada!", ""), Feed.LispishIn(At("shop"), ".", "Ada"));
    }

    // What publish keeps back as junk or as a secret is kept out of an image too.
    [Theory]
    [InlineData("console")]
    [InlineData("web")]
    public void Docker_is_given_nothing_that_publish_would_keep_back(string kind)
    {
        New(kind, "shop");

        Assert.Equal(
            ["**/.*", "**/bin/", "**/obj/", "**/node_modules/", "**/[Nn][Uu][Gg][Ee][Tt].[Cc][Oo][Nn][Ff][Ii][Gg]", "tests/"],
            File.ReadAllLines(At("shop/.dockerignore")));
    }

    // The pages of the site show the Dockerfiles that new writes, and have to be kept as they are.
    [Theory]
    [InlineData("console", "publishing.md")]
    [InlineData("web", "installing.md")]
    public void The_site_shows_the_dockerfile_that_is_written(string kind, string page)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Lispish.slnx"))) root = root.Parent!;
        var text = File.ReadAllText(Path.Combine(root.FullName, "site", page)).ReplaceLineEndings("\n");

        // The version the page shows, which a release sets and tests/Versioning keeps current.
        LispishVersion.Pretend(Regex.Match(text, @"bittercoder/lispish:(\d+\.\d+)").Groups[1].Value + ".0");
        try
        {
            New(kind, "shop");
        }
        finally
        {
            LispishVersion.Pretend(null);
        }

        // The site shows the images for .NET 11, whichever .NET runs this.
        var written = File.ReadAllText(At("shop/Dockerfile")).ReplaceLineEndings("\n").Replace("-net10.0", "");
        Assert.Contains($"```dockerfile\n{written}```", text);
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

    [Theory]
    [InlineData("src")]
    [InlineData("tests")]
    public void A_file_where_a_folder_has_to_be_stops_it_before_anything_is_made(string name)
    {
        _folder.Write("shop/" + name, "mine");

        var (code, _, errors) = New("console", "shop");

        Assert.Equal(1, code);
        Assert.Contains("error: Files already there", errors);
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
    // Read in a project.lsp, these are not names.
    [InlineData("console", "true", "Not a project name")]
    [InlineData("console", "false", "Not a project name")]
    [InlineData("web", "nil", "Not a project name")]
    public void What_cannot_be_made_is_refused(string kind, string name, string title)
    {
        var (code, _, errors) = New(kind, name);

        Assert.Equal(1, code);
        Assert.Contains("error: " + title, errors);
        Assert.False(Directory.Exists(At(name)));
    }

    [Theory]
    [InlineData("library", "Acme.Strings", "acme/strings.lsp", "tests/strings.lsp")]
    [InlineData("library", "words", "words.lsp", "tests/words.lsp")]
    [InlineData("extension", "Acme.Strings", "Shouting.cs,acme/strings.lsp", "tests/strings.lsp")]
    public void Makes_the_files_of_a_library(string kind, string name, string sources, string test)
    {
        var (code, output, errors) = New(kind, name);

        Assert.Equal((0, ""), (code, errors));
        Assert.StartsWith($"Made a library in {name}.", output);
        Assert.Contains("lispish pack", output);
        Assert.Equal(
            new[] { ".gitignore", "README.md", $"{name}.csproj", test }.Concat(sources.Split(','))
                .Order(StringComparer.Ordinal),
            Directory.GetFiles(At(name), "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(At(name), f).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Empty(LibraryCheck.Run(At(name)));
        // The abstractions are asked for as the metadata asks for Lispish, and nothing names a version that goes stale.
        var csproj = File.ReadAllText(At($"{name}/{name}.csproj"));
        Assert.Contains($"Include=\"Lispish\" Value=\"{Version}\"", csproj);
        if (kind == "extension")
            Assert.Contains($"Include=\"lispish.abstractions\" Version=\"{VersionRequirement.AsPackage(Version)}\"", csproj);
        Assert.DoesNotContain("0.1.0", File.ReadAllText(At($"{name}/README.md")));
    }

    [Theory]
    [InlineData("library", "Acme..Strings", "Not a library name")]
    [InlineData("library", "Acme.1st", "Not a library name")]
    [InlineData("extension", "Acme.true value", "Not a library name")]
    [InlineData("library", "true", "Not a library name")]
    [InlineData("library", "Lispish.Extra", "Reserved library name")]
    [InlineData("library", "lispish", "Reserved library name")]
    [InlineData("library", "Tests.Extra", "Not a library name")]
    [InlineData("extension", "bin", "Not a library name")]
    public void A_name_that_a_library_cannot_have_makes_nothing(string kind, string name, string title)
    {
        var (code, _, errors) = New(kind, name);

        Assert.Equal(1, code);
        Assert.StartsWith($"error: {title}", errors);
        Assert.False(Directory.Exists(At(name)));
    }
}
