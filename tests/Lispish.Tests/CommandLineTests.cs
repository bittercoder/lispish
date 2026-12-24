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
        // Releases are 0.x for now, and 1.0.0 is what .NET gives a build that sets no version.
        Assert.StartsWith("0.", Built);
    }

    [Fact]
    public void A_program_can_read_the_version()
    {
        using var evaluator = new Evaluator();
        var version = evaluator.Eval(Parser.ParseAll("(lispish-version)").First());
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
            $"error: {folder.Path} is a folder, not a file. Name a .lsp file to run, or use lispish fmt {folder.Path} to format the files in it.\n",
            errors.ToString().ReplaceLineEndings("\n"));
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
