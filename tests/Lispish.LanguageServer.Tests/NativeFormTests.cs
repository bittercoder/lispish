using System.Text.Json.Nodes;
using Lispish.Extension.Tests;

namespace Lispish.LanguageServer.Tests;

/// <summary>
/// What an editor does with forms that no tool knows by name: they are written in C#, and the server is given an
/// evaluator that has them. All it knows of them comes from their parts.
/// </summary>
public class NativeFormTests
{
    private const string Uri = "file:///a.lsp";

    private static Evaluator Make()
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        evaluator.DefineForm(OtherForms.WithAll);
        evaluator.DefineForm(OtherForms.DefTwice);
        return evaluator;
    }

    private static (TestClient Client, ReferencesTests.Marked At) Open(string marked)
    {
        var at = new ReferencesTests.Marked(marked);
        var client = new TestClient(Make);
        client.Initialize();
        client.Open(Uri, at.Text);
        return (client, at);
    }

    private static JsonNode Ask(string method, string marked, Action<JsonObject>? more = null)
    {
        var (client, at) = Open(marked);
        using (client)
        {
            var parameters = ReferencesTests.Params(at);
            more?.Invoke(parameters);
            return client.Request(method, parameters)["result"]!;
        }
    }

    [Fact]
    public void RenameChangesANameThatAFormBindsWhereItIsSeen()
    {
        const string source = "(define i 9)\n(for-range (^i 0 i) (print i) (then (+ i 1)))\n(print i)\n";
        var changes = Ask("textDocument/rename", source, p => p["newName"] = "n")["changes"]![Uri]!.AsArray();
        // Not the i that the range goes to, which is the one around it, or any outside the form.
        Assert.Equal(["1:12", "1:26", "1:38"], changes
            .Select(c => $"{c!["range"]!["start"]!["line"]}:{c["range"]!["start"]!["character"]}").Order());
    }

    [Fact]
    public void DefinitionOfAUseIsWhereTheFormBindsIt()
    {
        var found = Ask("textDocument/definition", "(for-range (i 0 3) (print ^i))\n");
        var start = (found is JsonArray many ? many[0]! : found)["range"]!["start"]!;
        Assert.Equal((0, 12), ((int)start["line"]!, (int)start["character"]!));
    }

    [Fact]
    public void ANameThatAFormDefinesIsInTheOutline()
    {
        var found = Ask("textDocument/documentSymbol", "^(def-twice width 21)\n").AsArray();
        Assert.Equal("width", (string?)Assert.Single(found)!["name"]);
    }

    [Fact]
    public void HoverGivesHowAFormIsWrittenAndWhatItDoes()
    {
        var said = Ask("textDocument/hover", "(for-ran^ge (i 0 3) 1)\n").ToJsonString();
        Assert.Contains("[:by step]", said);
        Assert.Contains("Evaluates the body with name bound", said);
    }

    [Theory]
    [InlineData("(for-r^\n", "for-range")]
    [InlineData("(for-range (index 0 3) (print ind^))\n", "index")]
    [InlineData("(for-range (i 0 3) (unt^))\n", "until")]
    public void CompletionKnowsAFormAndWhatItBinds(string marked, string offered)
    {
        var found = Ask("textDocument/completion", marked);
        var items = found as JsonArray ?? found["items"]!.AsArray();
        Assert.Contains(offered, items.Select(i => (string?)i!["label"]));
    }

    [Fact]
    public void SignatureHelpMarksThePartAtTheCursor()
    {
        var found = Ask("textDocument/signatureHelp", "(for-range (i 0 3) :by ^)\n");
        Assert.Equal(1, (int)found["activeParameter"]!);
        Assert.Equal(ForRange.Form.Signature, (string?)found["signatures"]![0]!["label"]);
    }

    [Fact]
    public void FormattingIndentsAFormsBody()
    {
        var edits = Ask("textDocument/formatting", "(for-range (i 0 3)\n(print i))\n").AsArray();
        Assert.Equal("(for-range (i 0 3)\n  (print i))\n", (string?)Assert.Single(edits)!["newText"]);
    }

    // The words of a form's clauses are keywords, and the name it binds is a variable rather than a call.
    [Fact]
    public void SemanticTokensTellTheClauseWordsAndTheNames()
    {
        const string source = "(for-range (i 0 3) (then i))\n";
        var data = Ask("textDocument/semanticTokens/full", source)["data"]!.AsArray().Select(n => (int)n!).ToArray();
        var (tokens, column) = (new List<(int Column, int Type)>(), 0);
        for (var i = 0; i < data.Length; i += 5)
            tokens.Add((column += data[i + 1], data[i + 3]));
        // In the order of the legend: macro 1, variable 2, keyword 5.
        Assert.Contains((source.IndexOf("for-range", StringComparison.Ordinal), 5), tokens);
        Assert.Contains((source.IndexOf("(i", StringComparison.Ordinal) + 1, 2), tokens);
        Assert.Contains((source.IndexOf("then", StringComparison.Ordinal), 5), tokens);
    }
}
