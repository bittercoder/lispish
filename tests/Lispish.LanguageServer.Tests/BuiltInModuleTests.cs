using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>The names of the modules that ship with Lispish, which there are no files of.</summary>
[LooseByDefault]
public class BuiltInModuleTests
{
    private const string Uri = "file:///a.lsp";

    private const string Require = "(require lispish.frames :as f)\n(def df (f/columns :a [1]))\n";

    private static TestClient Open(string text)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client;
    }

    private static JsonObject At(int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(Uri),
        ["position"] = TestClient.Position(line, character)
    };

    private static IEnumerable<string> Completions(TestClient client, int line, int character) =>
        client.Request("textDocument/completion", At(line, character))["result"]!["items"]!.AsArray()
            .Select(i => (string)i!["label"]!);

    [Fact]
    public void CompletesANameAfterTheAlias()
    {
        using var client = Open(Require + "(f/wh)");

        Assert.Equal(["f/where"], Completions(client, 2, 5));
    }

    [Fact]
    public void CompletesEveryExportAfterTheAliasAndSlash()
    {
        using var client = Open(Require + "(f/)");

        var names = Completions(client, 2, 3).ToList();

        Assert.Contains("f/where", names);
        Assert.Contains("f/read", names);
    }

    [Theory]
    [InlineData("(f/where df (> :a 0))", "(f/where frame test)", "where the test is true", "macro from lispish.frames")]
    [InlineData("(f/column df :a)", "(f/column frame name)", "The values of the column", "function from lispish.frames")]
    public void HoverShowsHowItIsCalledAndWhatItDoes(string source, string signature, string doc, string kind)
    {
        using var client = Open(Require + source);

        var hover = (string)client.Request("textDocument/hover", At(2, 3))["result"]!["contents"]!["value"]!;

        Assert.Contains(signature, hover);
        Assert.Contains(doc, hover);
        Assert.Contains(kind, hover);
    }

    [Fact]
    public void SignatureHelpNamesTheParameters()
    {
        using var client = Open(Require + "(f/column df )");

        var help = client.Request("textDocument/signatureHelp", At(2, 13))["result"]!;

        Assert.Equal("(f/column frame name)", (string)help["signatures"]![0]!["label"]!);
        Assert.Equal(1, (int)help["activeParameter"]!);
    }

    [Fact]
    public void AReferredNameHasHelpToo()
    {
        using var client = Open("(require lispish.frames :refer (where))\n(where )");

        var help = client.Request("textDocument/signatureHelp", At(1, 7))["result"]!;

        Assert.Equal("(where frame test)", (string)help["signatures"]![0]!["label"]!);
    }

    // There is no file to go to, or to change.
    [Fact]
    public void NothingLeadsIntoTheModule()
    {
        using var client = Open(Require + "(f/column df :a)\n(f/column df :a)");

        Assert.Null(client.Request("textDocument/definition", At(2, 3))["result"]);
        Assert.NotNull(client.Request("textDocument/rename",
            new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["position"] = TestClient.Position(2, 3), ["newName"] = "g" })["error"]);
        var references = client.Request("textDocument/references", At(2, 3))["result"]!.AsArray();
        Assert.All(references, r => Assert.Equal(Uri, (string)r!["uri"]!));
    }

    [Fact]
    public void TheWordsOfAnExpressionAreNotUndefined()
    {
        using var client = Open(Require
            + "(f/sort-by (f/where df (> (col \"a\") 0)) (desc :a))\n(f/with df :b (lit :x))\n(f/where df (> :a nope))");

        var messages = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => (string)d!["message"]!);

        Assert.Equal(["'nope' is not defined"], messages);
    }

    [Fact]
    public void TheSummariesOfAnExpressionAreNotUndefined()
    {
        using var client = Open(Require
            + "(f/agg (f/group-by df :a (:b (+ :a 1))) :s (sum :a) :m (mean :a) :d (median :a) :n (n-distinct :a))\n"
            + "(f/with df :share (/ :a (sum :a)))\n(f/where df (> :a (mean :a)))");

        Assert.Empty(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => (string)d!["message"]!));
    }

    private static IEnumerable<string> Messages(TestClient client) =>
        client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => (string)d!["message"]!);

    [Theory]
    [InlineData("(f/column 5 :a)", "this is an Integer\nPass a value of type Frame in its place")]
    [InlineData("(f/column df 5)", "this is an Integer\nPass a value of type (or Keyword String")]
    [InlineData("(defn total [(d :type Frame)] (inc (f/column d :a)))", "this is a vector\nPass a value of type Number in its place")]
    // Its options declare types of their own, beside those of its other parameters.
    [InlineData("(f/join 5 df :on :a)", "this is an Integer")]
    public void AnArgumentThatDoesNotFitTheTypeIsReported(string source, string message)
    {
        using var client = Open(Require + source);

        Assert.StartsWith(message, Assert.Single(Messages(client)));
    }

    [Fact]
    public void AReferredFunctionIsJudgedByItsTypesToo()
    {
        using var client = Open("(require lispish.frames :refer (column))\n(column 5 :a)");

        Assert.StartsWith("this is an Integer\nPass a value of type Frame in its place", Assert.Single(Messages(client)));
    }

    [Fact]
    public void SignatureHelpSaysWhatTheCallReturns()
    {
        using var client = Open(Require + "(f/column df )");

        var help = client.Request("textDocument/signatureHelp", At(2, 13))["result"]!;

        Assert.Contains("Vector", (string)help["signatures"]![0]!["documentation"]!);
    }

    [Theory]
    [InlineData("(f/column df :a)")]
    [InlineData("(f/column df :a)\n")]
    public void HoverSaysTheTypes(string source)
    {
        using var client = Open(Require + source);

        var hover = (string)client.Request("textDocument/hover", At(2, 3))["result"]!["contents"]!["value"]!;

        Assert.Contains("Frame", hover);
    }
}
