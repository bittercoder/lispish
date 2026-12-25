using System.Diagnostics;

namespace Lispish.Web.Tests;

/// <summary>lispish-web runs a project as lispish does, in an evaluator that has the web forms.</summary>
public sealed class ProjectTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-web-project-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string version, string main = """(System.Console:WriteLine (System.String:Join " " *args*))""")
    {
        File.WriteAllText(Path.Combine(_folder, "project.lsp"), $"""
            (project site
              (:lispish "{version}")
              (:main "server.lsp"))
            """);
        File.WriteAllText(Path.Combine(_folder, "server.lsp"), main);
    }

    // What a project written today asks for, which this build meets even if it is a release candidate.
    private static string Today
    {
        get
        {
            using var evaluator = new Evaluator();
            var built = ((StringValue)evaluator.EvalAll("(lispish-version)")).Value;
            return built.Contains('-') ? built : built[..built.LastIndexOf('.')];
        }
    }

    private (int Code, string Output, string Errors) Run(string input, params string[] args)
    {
        var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        var start = new ProcessStartInfo(host, [Path.Combine(AppContext.BaseDirectory, "lispish-web.dll"), .. args])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _folder
        };
        using var process = Process.Start(start)!;
        process.StandardInput.Write(input);
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Trim(), errors.Result.Trim());
    }

    [Fact]
    public void With_no_arguments_the_project_here_is_run()
    {
        Write(Today, "(System.Console:WriteLine \"ran\")\n(endpoint-name 'get \"/a\")");
        Assert.Equal((0, "ran", ""), Run(""));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("project.lsp")]
    public void A_project_that_is_named_is_given_the_other_arguments(string project)
    {
        Write(Today);
        Assert.Equal((0, "a b", ""), Run("", project, "a", "b"));
    }

    [Fact]
    public void A_project_for_a_newer_lispish_is_refused()
    {
        Write("99.0");
        var (code, output, errors) = Run("");
        Assert.Equal((1, ""), (code, output));
        Assert.Contains("error: This Lispish is too old for the project", errors);
        Assert.Contains("The project needs Lispish 99.0 or later", errors);
    }

    [Fact]
    public void Repl_is_the_repl_in_a_project()
    {
        Write("99.0");
        var (code, output, _) = Run("(+ 1 2)\n", "repl");
        Assert.Equal(0, code);
        Assert.Contains("3", output);
    }

    [Fact]
    public void Files_are_still_run_in_turn()
    {
        File.WriteAllText(Path.Combine(_folder, "a.lsp"), "(define x \"from a\")");
        File.WriteAllText(Path.Combine(_folder, "b.lsp"), "(System.Console:WriteLine x)");
        Assert.Equal((0, "from a", ""), Run("", "a.lsp", "b.lsp"));
    }
}
