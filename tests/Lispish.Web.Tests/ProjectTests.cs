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

    private static string Today => VersionRequirement.ForNewProject(LispishVersion.Current);

    private Process Start(params string[] args) => Start(null, args);

    private Process Start(string? urls, string[] args)
    {
        var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        var start = new ProcessStartInfo(host, [Path.Combine(AppContext.BaseDirectory, "lispish-web.dll"), .. args])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _folder
        };
        if (urls is not null) start.Environment["ASPNETCORE_URLS"] = urls;
        return Process.Start(start)!;
    }

    private (int Code, string Output, string Errors) Run(string input, params string[] args)
    {
        using var process = Start(args);
        process.StandardInput.Write(input);
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Trim(), errors.Result.Trim());
    }

    private const string Lib = """
        (require lispish.testing :refer (deftest is))
        (define (greeting) "ran")
        (deftest "greets" (is (= "ran" (greeting))))
        """;

    // The files are one program, so a library that keeps tests beside its functions is run with what calls them.
    [Fact]
    public void A_file_of_definitions_and_tests_is_run_with_the_files_that_use_it()
    {
        File.WriteAllText(Path.Combine(_folder, "lib.lsp"), Lib);
        File.WriteAllText(Path.Combine(_folder, "main.lsp"), "(System.Console:WriteLine (greeting))");

        Assert.Equal((0, "ran", ""), Run("", "lib.lsp", "main.lsp"));
    }

    [Fact]
    public void Files_that_only_define_and_test_are_refused()
    {
        File.WriteAllText(Path.Combine(_folder, "lib.lsp"), Lib);
        File.WriteAllText(Path.Combine(_folder, "more.lsp"), "(define x 1)");

        var (code, _, errors) = Run("", "more.lsp", "lib.lsp");

        Assert.Equal(1, code);
        Assert.Contains("Run lispish-web test lib.lsp.", errors);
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
    public void Repl_takes_no_arguments()
    {
        var (code, output, errors) = Run("", "repl", "server.lsp");
        Assert.Equal((2, ""), (code, output));
        Assert.StartsWith("lispish-web: repl takes no arguments", errors);
    }

    [Fact]
    public void Files_are_still_run_in_turn()
    {
        File.WriteAllText(Path.Combine(_folder, "a.lsp"), "(define x \"from a\")");
        File.WriteAllText(Path.Combine(_folder, "b.lsp"), "(System.Console:WriteLine x)");
        Assert.Equal((0, "from a", ""), Run("", "a.lsp", "b.lsp"));
    }

    // As with lispish, a path in a file is from the folder the file is in, not the one the command was run in.
    [Theory]
    [InlineData("""(require "../src/m.lsp" :as m) (System.Console:WriteLine m/greeting)""")]
    [InlineData("""(load "sib.lsp") (System.Console:WriteLine greeting)""")]
    public void A_file_in_another_folder_finds_files_from_its_own(string program)
    {
        Directory.CreateDirectory(Path.Combine(_folder, "src"));
        Directory.CreateDirectory(Path.Combine(_folder, "tests"));
        File.WriteAllText(Path.Combine(_folder, "src", "m.lsp"), "(module m (export greeting)) (define greeting \"found\")");
        File.WriteAllText(Path.Combine(_folder, "tests", "sib.lsp"), "(define greeting \"found\")");
        File.WriteAllText(Path.Combine(_folder, "tests", "run.lsp"), program);
        Assert.Equal((0, "found", ""), Run("", "tests/run.lsp"));
    }

    [Fact]
    public void An_error_in_a_file_names_it_as_it_was_given()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "tests"));
        File.WriteAllText(Path.Combine(_folder, "tests", "run.lsp"), "(+ 1 nothing)");
        var (code, _, errors) = Run("", "tests/run.lsp");
        Assert.Equal(1, code);
        Assert.Contains("┌─ tests/run.lsp:1:6", errors);
    }


    // The console is where the report is read, so the log of it, which has the stack trace, is not shown there too.
    [Fact]
    public async Task The_console_shows_an_error_in_an_endpoint_once()
    {
        File.WriteAllText(Path.Combine(_folder, "server.lsp"), """
            (defendpoints Failing (get "/fails" () string (/ "one" 2)))
            (serve :urls "http://127.0.0.1:0")
            """);
        using var process = Start("server.lsp");
        var cancel = TestContext.Current.CancellationToken;
        var errors = process.StandardError.ReadToEndAsync(cancel);
        var listening = await process.StandardOutput.ReadLineAsync(cancel);
        var output = process.StandardOutput.ReadToEndAsync(cancel);
        using var client = new HttpClient();
        var address = listening!.Split(' ')[2].TrimEnd('.');

        var response = await client.GetAsync(address + "/fails", cancel);
        await Task.Delay(1000, cancel); // the console logger writes on a thread of its own
        process.Kill();

        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
        var shown = await output + await errors;
        Assert.Single(shown.Split('\n'), line => line.Contains("error: ", StringComparison.Ordinal));
        Assert.DoesNotContain("EvalException", shown);
        Assert.DoesNotContain("fail:", shown);
    }

    [Fact]
    public async Task A_new_web_project_checks_passes_its_test_and_serves()
    {
        var project = Path.Combine(_folder, "site");
        Assert.Equal(0, New.Run("web", project, TextWriter.Null, TextWriter.Null));
        Assert.Equal((0, "Checked 3 files: no problems.", ""), Run("", "check", "site"));
        Assert.Equal((0, "1 test passed.", ""), Run("", "test", "site"));

        // Port 0 is any free one, and the program says which it got.
        using var process = Start("http://127.0.0.1:0", ["site"]);
        var cancel = TestContext.Current.CancellationToken;
        var listening = await process.StandardOutput.ReadLineAsync(cancel);
        using var client = new HttpClient();
        var address = listening!.Split(' ')[2].TrimEnd('.');
        var said = await client.GetStringAsync(address + "/hello/Ada", cancel);
        process.Kill();
        Assert.Equal("Hello, Ada!", said);
    }
}
