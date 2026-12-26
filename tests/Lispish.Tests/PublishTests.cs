namespace Lispish.Tests;

/// <summary><c>lispish publish</c>: a folder that holds what a program needs to run, and nothing to build it with.</summary>
public sealed class PublishTests : IDisposable
{
    private static string Today => VersionRequirement.ForNewProject(LispishVersion.Current);

    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private string At(string name) => Path.Combine(_folder.Path, name);

    private (int Code, string Output, string Errors) Publish(string? to = null, string path = "app", bool web = false)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Publish.Run(At(path), to is null ? null : At(to), output, errors,
            make: web ? () => new Evaluator() : null);
        return (code, _folder.Said(output), _folder.Said(errors));
    }

    private IEnumerable<string> FilesOf(string folder) =>
        Directory.GetFiles(At(folder), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(At(folder), f).Replace('\\', '/')).Order(StringComparer.Ordinal);

    private void Project(string main = "(require \"lib.lsp\")\n(System.Environment:Exit (answer))")
    {
        _folder.Write("app/project.lsp", $"(project app (:lispish \"{Today}\") (:main \"src/app.lsp\"))");
        _folder.Write("app/src/app.lsp", main);
        _folder.Write("app/src/lib.lsp", "(define (answer) 7)");
    }

    [Fact]
    public void Publishes_what_runs_and_leaves_out_what_builds_and_tests_it()
    {
        Project();
        _folder.Write("app/data/names.txt", "Ada");
        _folder.Write("app/tests/answer.lsp", "(require \"../src/lib.lsp\")");
        _folder.Write("app/Dockerfile", "FROM x");
        _folder.Write("app/nuget.config", "<configuration />");
        _folder.Write("app/.env", "SECRET=1");
        _folder.Write("app/.git/config", "x");
        _folder.Write("app/bin/old.lsp", "(");
        _folder.Write("app/obj/x", "x");
        _folder.Write("app/node_modules/x.js", "x");

        var (code, output, errors) = Publish("out");

        Assert.Equal((0, ""), (code, errors));
        Assert.Equal("Published to out. Run it with: lispish out", output);
        Assert.Equal(
            [".lispish-published", "data/names.txt", "project.lsp", "src/app.lsp", "src/lib.lsp"], FilesOf("out"));
        Assert.Equal(7, Feed.LispishIn(At("out"), ".").Code);
    }

    // Check does not judge the .csproj under such a file, and the copy that is published has none above it.
    [Fact]
    public void A_library_that_is_named_from_above_the_project_is_published()
    {
        Project("(require \"lib.lsp\")");
        _folder.Write("Directory.Build.props",
            "<Project><PropertyGroup><PackageId>Acme</PackageId></PropertyGroup></Project>");
        _folder.Write("app/words.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <EmbeddedResource Include="acme\**\*.lsp" LogicalName="lispish/acme/%(RecursiveDir)%(Filename).lsp" />
              </ItemGroup>
            </Project>
            """);
        _folder.Write("app/acme/words.lsp", "(module acme.words (export))");

        var (code, _, errors) = Publish("out");

        Assert.Equal((0, ""), (code, errors));
    }

    [Fact]
    public void With_no_folder_named_it_is_bin_publish_and_publishing_again_replaces_it()
    {
        Project("(require \"lib.lsp\")");
        _folder.Write("app/old.txt", "old");
        Assert.Equal(0, Publish().Code);
        File.Delete(At("app/old.txt"));

        var (code, output, errors) = Publish();

        Assert.Equal((0, ""), (code, errors));
        Assert.Equal("Published to app/bin/publish. Run it with: lispish app/bin/publish", output);
        Assert.Equal([".lispish-published", "project.lsp", "src/app.lsp", "src/lib.lsp"], FilesOf("app/bin/publish"));
    }

    [Fact]
    public void What_was_published_inside_the_project_is_not_part_of_it()
    {
        Project("(require \"lib.lsp\")");
        Assert.Equal(0, Publish("app/dist").Code);
        Assert.Equal(0, Publish("app/dist").Code);
        var output = new StringWriter();

        Assert.Equal(0, Check.Run(At("app"), output, TextWriter.Null));

        Assert.Equal("Checked 2 files: no problems.", output.ToString().Trim());
        Assert.Equal([".lispish-published", "project.lsp", "src/app.lsp", "src/lib.lsp"], FilesOf("app/dist"));
    }

    [Theory]
    [InlineData("(defendpoints E (get \"/a\" () int 1))\n(serve)")]
    [InlineData("(serve)")]
    [InlineData("(when true (serve))")]
    [InlineData("(require \"web.lsp\")")]
    public void A_web_program_is_published_by_lispish_web(string main)
    {
        Project(main);

        var (code, _, errors) = Publish("out");

        Assert.Equal(1, code);
        Assert.Contains("error: Web program", errors);
        Assert.Contains("lispish-web publish", errors);
        Assert.False(Directory.Exists(At("out")));

        // These tests have no host to check the web forms with, so what it says of them is not looked at.
        var published = Publish("out", web: true);
        Assert.Equal((0, "Published to out. Run it with: lispish-web out"), (published.Code, published.Output));
    }

    [Theory]
    [InlineData("(define (serve) 1)\n(serve)")]
    [InlineData("(require \"lib.lsp\")\n(quote (serve))")]
    // Names of the program's own that are only written as a call of the host would be.
    [InlineData("(define (run serve) (serve))")]
    [InlineData("(define (f service) service)\n(define g (lambda (serve service) 1))")]
    [InlineData("(define (f) (let (serve 1 service 2) serve))")]
    public void A_program_with_a_serve_of_its_own_is_not_a_web_program(string main)
    {
        Project(main);

        Assert.Equal((0, "Published to out. Run it with: lispish out", ""), Publish("out"));
    }

    [Fact]
    public void A_project_file_that_is_named_is_published_beside_it()
    {
        Project("(require \"lib.lsp\")");
        var (output, errors) = (new StringWriter(), new StringWriter());

        Assert.Equal(0, Lispish.Publish.Run(At("app/project.lsp"), null, output, errors));

        Assert.Equal("Published to app/bin/publish. Run it with: lispish app/bin/publish", _folder.Said(output));
    }

    [Fact]
    public void A_folder_that_cannot_be_put_in_place_leaves_the_old_one()
    {
        _folder.Write("out/kept.txt", "old");

        Assert.ThrowsAny<IOException>(() => Folders.Replace(At("out"), At("missing"), At("out.old")));

        Assert.Equal("old", File.ReadAllText(At("out/kept.txt")));
        Assert.False(Directory.Exists(At("out.old")));
    }

    // chflags is how a folder is kept from being moved here, as one in use is on Windows.
    [Fact]
    public void A_publish_that_fails_leaves_nothing_beside_the_folder()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "needs chflags");
        Project("(require \"lib.lsp\")");
        Assert.Equal(0, Publish("out").Code);
        Flags("uchg", At("out"));
        try
        {
            var (code, _, errors) = Publish("out");

            Assert.Equal(1, code);
            Assert.Contains("error: Folder could not be written", errors);
            Assert.Equal(["app", "out"],
                Directory.GetDirectories(_folder.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            Flags("nouchg", At("out"));
        }

        static void Flags(string flag, string path)
        {
            using var process = System.Diagnostics.Process.Start("chflags", [flag, path]);
            process.WaitForExit();
        }
    }

    [Fact]
    public void A_published_file_that_the_editor_closes_is_forgotten()
    {
        Project("(require \"lib.lsp\")");
        Assert.Equal(0, Publish("app/dist").Code);
        var workspace = new Lispish.LanguageServer.Workspace();
        workspace.AddFolder(new Uri(At("app")).AbsoluteUri);
        var uri = new Uri(At("app/dist/src/app.lsp")).AbsoluteUri;
        workspace.SetOpen(uri, "(define x 1)");

        workspace.Close(uri);

        Assert.Equal(3, workspace.Files.Count());
    }

    [Fact]
    public void Folders_beside_the_one_published_to_are_left_alone()
    {
        Project("(require \"lib.lsp\")");
        _folder.Write("out.new/mine.txt", "keep");
        _folder.Write("out.old/mine.txt", "keep");

        Assert.Equal(0, Publish("out").Code);
        Assert.Equal(0, Publish("out").Code);

        Assert.Equal("keep", File.ReadAllText(At("out.new/mine.txt")));
        Assert.Equal("keep", File.ReadAllText(At("out.old/mine.txt")));
        Assert.Equal(["app", "out", "out.new", "out.old"],
            Directory.GetDirectories(_folder.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Fmt_leaves_alone_what_is_not_part_of_the_project()
    {
        Project("(require \"lib.lsp\")");
        Assert.Equal(0, Publish("app/dist").Code);
        const string Untidy = "(define   x 1)";
        string[] others = ["app/dist/src/app.lsp", "app/bin/a.lsp", "app/.hidden/a.lsp", "app/.#a.lsp"];
        foreach (var name in others) _folder.Write(name, Untidy);
        _folder.Write("app/src/lib.lsp", Untidy);
        var output = new StringWriter();

        Assert.Equal(0, FormatCommand.Run([At("app")], TextReader.Null, output, TextWriter.Null));

        Assert.Contains("lib.lsp", _folder.Said(output));
        Assert.All(others, name => Assert.Equal(Untidy, File.ReadAllText(At(name))));
    }

    // The editor is told of every file that is written, and what was published is not more of the project.
    [Fact]
    public void The_editor_does_not_take_in_what_is_published_while_it_is_open()
    {
        Project("(require \"lib.lsp\")");
        var workspace = new Lispish.LanguageServer.Workspace();
        workspace.AddFolder(new Uri(At("app")).AbsoluteUri);
        Assert.Equal(0, Publish("app/dist").Code);

        workspace.DiskChanged(new Uri(At("app/dist/src/app.lsp")).AbsoluteUri);

        Assert.Equal(3, workspace.Files.Count());
    }

    [Fact]
    public void Errors_that_check_finds_stop_it_and_nothing_is_written()
    {
        Project("(define x 1");

        var (code, output, errors) = Publish("out");

        Assert.Equal((1, ""), (code, output));
        Assert.Contains("src/app.lsp:1:1", errors);
        Assert.EndsWith("Nothing was published: check found 1 error. Fix what is shown above, then publish again.", errors);
        Assert.False(Directory.Exists(At("out")));
    }

    [Fact]
    public void Warnings_are_shown_and_do_not_stop_it()
    {
        Project("(require \"lib.lsp\")\n(define (f x) x)\n(f 1 2)");

        var (code, _, errors) = Publish("out");

        Assert.Equal(0, code);
        Assert.Contains("warning", errors);
    }

    [Theory]
    [InlineData("(load \"../../shared.lsp\")")]
    [InlineData("(require \"../tests/helper.lsp\")")]
    public void A_program_that_needs_a_file_that_is_not_published_is_refused(string main)
    {
        Project(main);
        _folder.Write("shared.lsp", "(define shared 1)");
        _folder.Write("app/tests/helper.lsp", "(define helper 1)");

        var (code, _, errors) = Publish("out");

        Assert.Equal(1, code);
        Assert.Contains("warning: ", errors);
        Assert.Contains("error: Published folder would not run", errors);
        Assert.False(Directory.Exists(At("out")));
    }

    [Theory]
    [InlineData("../shared.lsp")]
    [InlineData("tests/run.lsp")]
    public void A_main_file_that_is_not_published_is_refused(string main)
    {
        Project();
        _folder.Write("shared.lsp", "1");
        _folder.Write("app/tests/run.lsp", "1");
        _folder.Write("app/project.lsp", $"(project app (:lispish \"{Today}\") (:main \"{main}\"))");

        var (code, _, errors) = Publish("out");

        Assert.Equal(1, code);
        Assert.Contains("error: Main file is not published", errors);
        Assert.False(Directory.Exists(At("out")));
    }

    [Fact]
    public void A_package_that_the_project_does_not_list_is_refused()
    {
        Project("(require \"lib.lsp\")\n(package \"Newtonsoft.Json\" \"13.0.3\")");

        var (code, _, errors) = Publish("out");

        Assert.Equal(1, code);
        Assert.Contains("error: Package not listed", errors);
        Assert.Contains("(:packages (\"Newtonsoft.Json\" \"13.0.3\"))", errors);
        Assert.False(Directory.Exists(At("out")));
    }

    [Theory]
    [InlineData("app", "Output holds the project")]
    [InlineData("", "Output holds the project")]
    [InlineData("mine", "Output folder in use")]
    [InlineData("mine/note.txt", "Output is a file")]
    public void Only_an_empty_folder_or_an_earlier_publish_is_written_to(string to, string title)
    {
        Project("(require \"lib.lsp\")");
        _folder.Write("mine/note.txt", "keep");

        var (code, _, errors) = Publish(to);

        Assert.Equal(1, code);
        Assert.Contains("error: " + title, errors);
        Assert.Equal("keep", File.ReadAllText(At("mine/note.txt")));
        Assert.Equal(["project.lsp", "src/app.lsp", "src/lib.lsp"], FilesOf("app"));
    }
}

/// <summary><c>lispish publish</c> of a project with packages.</summary>
public class PublishPackageTests(Feed feed) : IClassFixture<Feed>
{
    [PackageFact]
    public void A_published_project_takes_its_packages_with_it()
    {
        feed.Write("pub/project.lsp", $"""
            (project app
              (:lispish "{LispishVersion.Current}")
              (:packages ("{feed.Greeter}" "1.0.0"))
              (:main "app.lsp"))
            """);
        feed.Write("pub/app.lsp", $"(System.Console:WriteLine ({feed.Id}.Greeter:Greet \"Ada\"))");

        var (code, output, errors) = feed.Lispish("pub", ["publish", "-o", "../published"]);

        Assert.Equal((0, "Published to ../published. Run it with: lispish ../published", ""), (code, output, errors));
        Assert.True(File.Exists(Path.Combine(feed.Path, "published", "lispish.lock.json")));
        Directory.Move(Path.Combine(feed.Path, "pub"), Path.Combine(feed.Path, "gone"));
        var cache = Path.Combine(feed.Path, "published-cache");
        Assert.Equal((0, "hello Ada", ""), feed.Lispish("published", ["."],
            ("DOTNET_HOST_PATH", Path.Combine(feed.Path, "no-dotnet-here")), ("LISPISH_PACKAGE_CACHE", cache)));
        Assert.False(Directory.Exists(cache));
    }
}
