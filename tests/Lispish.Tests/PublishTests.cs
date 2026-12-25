namespace Lispish.Tests;

/// <summary><c>lispish publish</c>: a folder that holds what a program needs to run, and nothing to build it with.</summary>
public sealed class PublishTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private string At(string name) => Path.Combine(_folder.Path, name);

    private (int Code, string Output, string Errors) Publish(string? to = null, string path = "app")
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Publish.Run(At(path), to is null ? null : At(to), output, errors);
        string Said(StringWriter writer) => writer.ToString().ReplaceLineEndings("\n")
            .Replace("/private" + _folder.Path + "/", "").Replace(_folder.Path + Path.DirectorySeparatorChar, "").Trim();
        return (code, Said(output), Said(errors));
    }

    private IEnumerable<string> FilesOf(string folder) =>
        Directory.GetFiles(At(folder), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(At(folder), f).Replace('\\', '/')).Order(StringComparer.Ordinal);

    private void Project(string main = "(require \"lib.lsp\")\n(System.Environment:Exit (answer))")
    {
        _folder.Write("app/project.lsp", "(project app (:lispish \"0.1\") (:main \"src/app.lsp\"))");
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
        Assert.Equal(7, ExitOf(At("out")));
    }

    // exit ends the process, so the program is run in one of its own.
    private static int ExitOf(string project)
    {
        var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        using var process = System.Diagnostics.Process.Start(host,
            [Path.Combine(AppContext.BaseDirectory, "Lispish.dll"), project])!;
        process.WaitForExit();
        return process.ExitCode;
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

    [Fact]
    public void A_web_program_is_to_be_run_by_lispish_web()
    {
        Project("(require \"lib.lsp\")\n(defendpoints E (get \"/a\" () int (answer)))\n(serve)");

        Assert.Equal("Published to out. Run it with: lispish-web out", Publish("out").Output);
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
        _folder.Write("app/project.lsp", $"(project app (:lispish \"0.1\") (:main \"{main}\"))");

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
