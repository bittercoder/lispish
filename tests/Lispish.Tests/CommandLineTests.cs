using System.Reflection;
using Lispish;

namespace Lispish.Tests;

/// <summary>What the command line and the piped REPL say to what they cannot do.</summary>
public sealed class CommandLineTests
{
    private static (int? Status, string Output, string Errors) Options(params string[] args)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var status = CommandLine.Options(args, output, errors);
        return (status, output.ToString(), errors.ToString());
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Help_says_how_lispish_is_run(string option)
    {
        var (status, output, errors) = Options(option);
        Assert.Equal((0, ""), (status, errors));
        Assert.Contains("lispish [--errors=json|text] file.lsp [argument ...]", output);
        Assert.Contains("lispish fmt", output);
        Assert.Contains("lispish repl", output);
        Assert.Contains("project.lsp", output);
    }

    // Every project is given one version, so what these tests were built as is what lispish was.
    private static string Built => typeof(CommandLineTests).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    [Fact]
    public void The_version_is_the_one_the_build_was_given()
    {
        var (status, output, _) = Options("--version");
        Assert.Equal(0, status);
        Assert.Equal($"lispish {Built}", output.TrimEnd());
    }

    [Fact]
    public void A_program_can_read_the_version()
    {
        using var evaluator = new Evaluator();
        var version = evaluator.EvalAll("(lispish-version)");
        Assert.Equal(Built, Assert.IsType<StringValue>(version).Value);
    }

    [Theory]
    [InlineData("-e")]
    [InlineData("--eval")]
    public void An_unknown_option_is_named_with_the_usage(string option)
    {
        var (status, _, errors) = Options(option, "(+ 1 2)");
        Assert.Equal(2, status);
        Assert.StartsWith($"lispish: there is no {option} option", errors);
        Assert.Contains("usage: lispish", errors);
    }

    [Theory]
    [InlineData("main.lsp")]
    [InlineData("--errors=json")]
    public void What_is_not_an_option_of_its_own_is_left(string first) => Assert.Null(Options(first).Status);

    [Fact]
    public void A_folder_is_not_run()
    {
        using var folder = new ScriptFolder();
        var errors = new StringWriter();
        Assert.Equal(1, Script.Run(folder.Path, [], errors));
        Assert.Equal(
            $"error: {folder.Path} is a folder with no project.lsp. Name a .lsp file to run, or add a project.lsp to run the folder.\n",
            errors.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void With_no_arguments_the_project_in_the_current_folder_is_run()
    {
        using var folder = new ScriptFolder();
        var project = folder.Write("project.lsp", "(project a)");
        Assert.Equal([project], CommandLine.Program([], folder.Path)!);
    }

    [Fact]
    public void With_no_arguments_and_no_project_it_is_the_repl()
    {
        using var folder = new ScriptFolder();
        Assert.Null(CommandLine.Program([], folder.Path));
    }

    [Fact]
    public void Repl_asks_for_the_repl_even_in_a_project()
    {
        using var folder = new ScriptFolder();
        folder.Write("project.lsp", "(project a)");
        Assert.Null(CommandLine.Program(["repl"], folder.Path));
    }

    [Fact]
    public void The_repl_takes_no_arguments()
    {
        var (status, _, errors) = Options("repl", "main.lsp");
        Assert.Equal(2, status);
        Assert.StartsWith("lispish: repl takes no arguments", errors);
    }

    [Fact]
    public void What_is_given_is_run()
    {
        using var folder = new ScriptFolder();
        folder.Write("project.lsp", "(project a)");
        Assert.Equal(["a.lsp", "repl"], CommandLine.Program(["a.lsp", "repl"], folder.Path)!);
    }

    private static string Piped(string input)
    {
        var output = new StringWriter();
        Repl.Run(new StringReader(input), output);
        return output.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void Input_that_ends_inside_a_list_is_reported()
    {
        var output = Piped("(+ 1\n");
        Assert.Contains("error: Parse error", output);
        Assert.Contains("1 │ (+ 1\n", output);
    }

    [Fact]
    public void Input_that_ends_inside_a_string_is_reported() =>
        Assert.Contains("error: Parse error", Piped("\"abc\n"));

    [Fact]
    public void Input_that_ends_between_entries_is_not_an_error() =>
        Assert.DoesNotContain("error", Piped("(+ 1 2)\n"));
}
