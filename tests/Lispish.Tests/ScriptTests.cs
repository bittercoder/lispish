using System.Text.RegularExpressions;
using Lispish;

namespace Lispish.Tests;

/// <summary>A folder of .lsp files that is deleted after the test.</summary>
public sealed class ScriptFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("lispish-test-").FullName;

    public string Write(string name, string source)
    {
        var path = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source);
        return path;
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);

    /// <summary>What was written, with the paths of files in this folder as they are from it.</summary>
    public string Said(StringWriter writer) => writer.ToString().ReplaceLineEndings("\n")
        .Replace("/private" + Path + "/", "").Replace(Path + System.IO.Path.DirectorySeparatorChar, "").Trim();

    /// <summary>Runs a file, giving its exit code, what it added to the log, and what it reported.</summary>
    public (int Code, string Log, string Errors) Run(string file, params string[] args)
    {
        var errors = new StringWriter();
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.Parse("(def log (new System.Text.StringBuilder))"));
        var code = Script.Run(System.IO.Path.Combine(Path, file), args, errors, evaluator);
        return (code, evaluator.Eval(Parser.Parse("(.ToString log)")) is StringValue s ? s.Value : "", errors.ToString());
    }
}

public sealed class ScriptTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private const string Setup = "(defn say [x] (.Append log x))\n\n";

    private (int Code, string Log, string Errors) Run(string source, params string[] args)
    {
        _folder.Write("main.lsp", Setup + source);
        return _folder.Run("main.lsp", args);
    }

    [Fact]
    public void Evaluates_each_expression_in_turn() =>
        Assert.Equal((0, "ab", ""), Run("(say \"a\")\n(say \"b\")"));

    [Theory]
    [InlineData("(require lispish.testing :refer (deftest is))\n(deftest \"a\" (is false))")]
    [InlineData("(require lispish.testing :as t)\n(t/deftest \"a\" (t/is false))")]
    public void A_file_of_tests_is_not_run_in_silence(string source)
    {
        _folder.Write("main.lsp", source);

        var (code, _, errors) = _folder.Run("main.lsp");

        Assert.Equal(1, code);
        Assert.Contains("nothing was tested", errors);
        Assert.Contains("lispish test ", errors);
    }

    // A program may keep tests beside what they test, or run them itself.
    [Theory]
    [InlineData("(require lispish.testing :refer (deftest is))\n(deftest \"a\" (is true))\n(say \"ran\")")]
    [InlineData("(require lispish.testing :refer (deftest is registered-tests))\n(deftest \"a\" (is true))\n(say (str \"ra\" \"n\"))\n(registered-tests)")]
    public void A_program_with_tests_in_it_runs(string source) =>
        Assert.Equal((0, "ran", ""), Run(source));

    // lispish test of a project runs its tests folder, so the file has to be named.
    [Theory]
    [InlineData(".")]
    [InlineData("project.lsp")]
    public void The_command_offered_for_a_projects_main_file_runs_its_tests(string named)
    {
        _folder.Write("project.lsp",
            $"(project app (:lispish \"{VersionRequirement.ForNewProject(LispishVersion.Current)}\") (:main \"src/app.lsp\"))");
        var main = _folder.Write("src/app.lsp",
            "(require lispish.testing :refer (deftest is))\n(deftest \"a\" (is true))");

        var (code, _, errors) = _folder.Run(named);

        Assert.Equal(1, code);
        var offered = Regex.Match(errors, @"Run lispish test (.+)\.\s*$").Groups[1].Value;
        Assert.True(Path.GetFileName(offered) == "app.lsp", errors);
        var said = new StringWriter();
        Assert.Equal(0, Testing.Run(Path.GetFullPath(offered, _folder.Path), said, said));
        Assert.Contains("1 test passed", said.ToString());
        Assert.True(File.Exists(main));
    }

    [Fact]
    public void Gives_the_arguments_as_args() =>
        Assert.Equal((0, "xy", ""), Run("(doseq [a *args*] (say a))", "x", "y"));

    [Fact]
    public void A_first_line_starting_with_a_shebang_is_skipped()
    {
        _folder.Write("main.lsp", "#!/usr/bin/env lispish\n(/ 1 0)");
        var (code, _, errors) = _folder.Run("main.lsp");
        Assert.Equal(1, code);
        Assert.Contains("main.lsp:2:6", errors);
    }

    [Theory]
    [InlineData("#!/usr/bin/env lispish\n(println 1)")]
    [InlineData("#!/usr/bin/env lispish\n(language :types :strict)\n(println 1)")]
    public void Check_takes_a_first_line_starting_with_a_shebang_as_a_comment(string source)
    {
        var said = new StringWriter();
        Assert.Equal(0, Check.Run(_folder.Write("main.lsp", source), said, said));
        Assert.Equal("Checked 1 file: no problems.", said.ToString().Trim());
    }

    [Fact]
    public void Editing_tools_take_a_first_line_starting_with_a_shebang_as_a_comment()
    {
        const string source = "#!/usr/bin/env -S lispish (x\n(say 1)\n";
        var line = source.IndexOf('\n');
        Assert.All(Highlighter.Classify(source)[..line], style => Assert.Equal(Style.Comment, style));
        Assert.Equal(source, Formatter.Format(source));
        Assert.Single(Parser.ParseAll(source));
        const string unindented = "#!/usr/bin/env -S lispish \"(\n(say\n1)";
        Assert.Equal("#!/usr/bin/env -S lispish \"(\n(say)\n1",
            Parinfer.Apply(Parinfer.Mode.Indent, unindented, unindented, unindented.Length).Text);
    }

    [Fact]
    public void An_error_stops_the_script_and_names_the_file()
    {
        var (code, log, errors) = Run("(say 1)\n(/ 1 0)\n(say 2)");
        Assert.Equal((1, "1"), (code, log));
        Assert.Contains("Division by zero", errors);
        Assert.Contains("main.lsp:4:6", errors);
    }

    [Fact]
    public void A_parse_error_names_the_file()
    {
        var (code, _, errors) = Run("(say 1");
        Assert.Equal(1, code);
        Assert.Contains("main.lsp", errors);
        Assert.Contains("Unterminated", errors);
    }

    [Fact]
    public void An_error_is_shown_with_its_source()
    {
        var (_, _, errors) = Run("(say (+ 1 nope))");
        Assert.StartsWith("error: Unbound symbol", errors);
        Assert.Contains("main.lsp:3:11", errors);
        Assert.Contains("3 │ (say (+ 1 nope))", errors);
        Assert.Contains("  │           ^^^^", errors);
    }

    [Fact]
    public void A_parse_error_is_shown_with_its_source()
    {
        var (_, _, errors) = Run("(say 1");
        Assert.Contains("3 │ (say 1", errors);
        Assert.Contains("^ Unterminated list", errors);
    }

    [Fact]
    public void A_missing_file_is_reported()
    {
        var errors = new StringWriter();
        Assert.Equal(1, Script.Run(Path.Combine(_folder.Path, "none.lsp"), [], errors));
        Assert.Contains("none.lsp", errors.ToString());
    }
}
