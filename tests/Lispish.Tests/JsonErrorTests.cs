using System.Text.Json.Nodes;

namespace Lispish.Tests;

/// <summary>What lispish --errors=json writes: one object to a line for each error, with its places and fixes.</summary>
[TestClass(DisableParallelization = true)]
public class JsonErrorTests
{
    private static JsonNode[] Reports(string source, int code = 1)
    {
        using var folder = new ScriptFolder();
        var path = folder.Write("main.lsp", source);
        var errors = new StringWriter();
        using var evaluator = new Evaluator();
        Assert.Equal(code, Script.Run(path, [], errors, evaluator, json: true));
        return [.. errors.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!)];
    }

    private static string Place(JsonNode at) =>
        $"{at["line"]}:{at["column"]}-{at["endLine"]}:{at["endColumn"]}";

    [Fact]
    public void An_error_has_its_message_places_and_fixes()
    {
        var report = Assert.Single(Reports("(define total 1)\n(+ totl 1)"));

        Assert.Equal("error", (string?)report["severity"]);
        Assert.Equal("script", (string?)report["source"]);
        Assert.Equal("Unbound symbol", (string?)report["title"]);
        Assert.Equal("Unbound symbol: totl", (string?)report["message"]);
        Assert.Equal("Did you mean total?", (string?)report["hint"]);

        var label = report["labels"]![0]!;
        Assert.True((bool)label["primary"]!);
        Assert.EndsWith("main.lsp", (string?)label["file"]);
        Assert.True(Path.IsPathRooted((string)label["file"]!));
        Assert.Equal("2:4-2:8", Place(label));
        Assert.Equal("nothing is named totl", (string?)label["text"]);

        var fix = report["fixes"]![0]!;
        Assert.Equal("likely", (string?)fix["confidence"]);
        var edit = fix["edits"]![0]!;
        Assert.Equal("2:4-2:8", Place(edit));
        Assert.Equal("total", (string?)edit["newText"]);
        Assert.Equal(label["file"]!.ToString(), edit["file"]!.ToString());
    }

    [Fact]
    public void What_was_expected_and_given_and_the_calls_are_there()
    {
        var report = Assert.Single(Reports("(define (add a b) (+ a b))\n(define (f) (add 1))\n(define x (f))"));

        Assert.Equal("The function add takes 2 arguments:", (string?)report["expectedIntro"]);
        Assert.Equal("(add a b)", (string?)report["expected"]);
        Assert.Null(report["actual"]);
        Assert.Equal(2, report["labels"]!.AsArray().Count);
        Assert.False((bool)report["labels"]![1]!["primary"]!);
        var call = report["calls"]![0]!;
        Assert.Equal(("f", 3), ((string?)call["function"], (int)call["line"]!));
    }

    [Fact]
    public void A_parse_error_has_its_places_in_the_file()
    {
        var report = Assert.Single(Reports("(define x (+ 1 2)\n"));

        Assert.EndsWith("main.lsp", (string?)report["labels"]![0]!["file"]);
        var edit = report["fixes"]![0]!["edits"]![0]!;
        Assert.Equal(("1:18-1:18", ")"), (Place(edit), (string?)edit["newText"]));
    }

    [Fact]
    public void A_crashed_process_is_an_object_too()
    {
        var report = Assert.Single(Reports("(spawn (lambda () (car 5)))\n(<! (timeout 300))", code: 0));

        Assert.Equal("process", (string?)report["source"]);
        Assert.StartsWith("#<pid", (string?)report["process"]);
    }

    [Fact]
    public void An_error_in_a_callback_that_dotnet_calls_is_an_object_too()
    {
        var report = Assert.Single(Reports(
            "(define t (new System.Threading.Thread (lambda () (first 5))))\n(.Start t)\n(.Join t)", code: 0));

        Assert.Equal("callback", (string?)report["source"]);
        Assert.Equal("Type mismatch", (string?)report["title"]);
    }

    [Fact]
    public void A_flow_that_failed_with_nothing_waiting_is_an_object_too()
    {
        var report = Assert.Single(Reports(
            "(flow f (a (flow/source (list 1))) (b (flow/map (lambda (x) (+ x \"a\"))) :in a)"
            + " (c (flow/sink (chan 10 :drop)) :in b))\n(define r (flow/start f))\n(<! (timeout 200))", code: 0));

        Assert.Equal("error", (string?)report["severity"]);
        Assert.Equal("flow", (string?)report["source"]);
        Assert.Equal("f", (string?)report["flow"]);
        Assert.Equal("b", (string?)report["node"]);
    }

    [Theory]
    [InlineData("--errors=json a.lsp --errors=text", true, "a.lsp --errors=text")]
    [InlineData("--errors=text a.lsp", false, "a.lsp")]
    [InlineData("a.lsp --errors=json", false, "a.lsp --errors=json")]
    public void The_option_comes_before_the_file(string args, bool json, string rest)
    {
        var (found, left) = Script.ErrorsOption(args.Split(' '));

        Assert.Equal((json, rest), (found, string.Join(' ', left)));
    }

    [Fact]
    public void An_unknown_format_is_not_taken() => Assert.Null(Script.ErrorsOption(["--errors=xml", "a.lsp"]).Json);
}
