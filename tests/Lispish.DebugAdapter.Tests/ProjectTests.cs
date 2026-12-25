using System.Text.Json.Nodes;

namespace Lispish.DebugAdapter.Tests;

/// <summary>What is launched may be a project, or the file that a project runs.</summary>
public sealed partial class AdapterTests
{
    private string Project(string clauses = "", string? version = null, string main = "(define x 1)\n(println \"ran\")\n")
    {
        Directory.CreateDirectory(Path.Combine(_folder, "src"));
        File.WriteAllText(Path.Combine(_folder, "project.lsp"), $"""
            (project todo
              (:lispish "{version ?? VersionRequirement.ForNewProject(LispishVersion.Current)}")
              {clauses}
              (:main "src/app.lsp"))
            """);
        var path = Path.Combine(_folder, "src", "app.lsp");
        File.WriteAllText(path, main);
        return path;
    }

    // What the program wrote to standard error, and the code it ended with.
    private (string Errors, int Code) Ended()
    {
        var code = _client.Event("exited")["body"]!["exitCode"]!.GetValue<int>();
        _client.Event("terminated");
        return (string.Concat(_client.Events("output")
            .Where(e => e["body"]!["category"]!.GetValue<string>() == "stderr")
            .Select(e => e["body"]!["output"]!.GetValue<string>())), code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("project.lsp")]
    public void AProjectRunsItsMainFileAndStopsInIt(string program)
    {
        var main = Project();
        Start(Path.Combine(_folder, program), null, (main, [2]));

        Assert.Equal("breakpoint", _client.Event("stopped")["body"]!["reason"]!.GetValue<string>());
        Assert.Equal(main, Top()["source"]!["path"]!.GetValue<string>());
        _client.Request("continue");
        Assert.Equal(("", 0), Ended());
    }

    [Theory]
    [InlineData("project.lsp")]
    [InlineData("src/app.lsp")]
    public void AProjectForANewerLispishIsNotRun(string program)
    {
        Project(version: "99.0");
        Start(Path.Combine(_folder, program));

        var (errors, code) = Ended();
        Assert.Equal(1, code);
        Assert.Contains("error: This Lispish is too old for the project", errors);
    }

    [Theory]
    [InlineData("project.lsp")]
    [InlineData("src/app.lsp")]
    public void TheProjectsPackagesAreLoaded(string program)
    {
        // A version that NuGet cannot read fails without a network, which shows that the packages were asked for.
        Project("(:packages (\"Acme.Lispish\" \"1.x\"))");
        Start(Path.Combine(_folder, program));

        var (errors, code) = Ended();
        Assert.Equal(1, code);
        Assert.Contains("error: Packages could not be loaded", errors);
    }

    [Fact]
    public void AFileThatIsNotTheProjectsRunsOnItsOwn()
    {
        Project(version: "99.0");
        var other = Path.Combine(_folder, "src", "other.lsp");
        File.WriteAllText(other, "(define y 1)\n");
        Start(other);

        Assert.Equal(("", 0), Ended());
    }

    [Fact]
    public void AFolderWithNoProjectFileIsNotLaunched()
    {
        _client.Request("initialize", new JsonObject { ["adapterID"] = "lispish" });
        var response = _client.Request("launch", new JsonObject { ["program"] = _folder });

        Assert.False(response["success"]!.GetValue<bool>());
        Assert.Contains("is a folder with no project.lsp", response["message"]!.GetValue<string>());
    }

    [Fact]
    public void AProjectFileThatCannotBeReadDoesNotStopAnotherFile()
    {
        var main = Project();
        File.WriteAllText(Path.Combine(_folder, "project.lsp"), "(project");
        Start(main);

        Assert.Equal(("", 0), Ended());
        Assert.Contains(_client.Output(), o => o.Contains("A project.lsp could not be read, so app.lsp is run on its own"));
    }
}
