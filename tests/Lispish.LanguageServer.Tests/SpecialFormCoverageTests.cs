using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>
/// Each special form is helped in the editor as far as its signature allows, without anything being written for it: that it
/// is completed, shows how it is written while it is being called, and offers the keywords it is written with. A new special
/// form is held to this by being in the evaluator's table, so none can be added that the editor leaves out.
/// </summary>
public class SpecialFormCoverageTests
{
    private const string Uri = "file:///a.lsp";

    // The forms from before 0.6.0 are still there for Common Lisp, and are not offered to Lispish.
    private static IEnumerable<string> Offered => Evaluator.SpecialForms.Except(["define", "lambda", "async-lambda"]);

    private static JsonNode? Request(TestClient client, string method, string text)
    {
        client.Open(Uri, text);
        return client.Request(method, new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(0, text.Length)
        })["result"];
    }

    [Fact]
    public void EverySpecialFormIsCompletedAsAKeyword()
    {
        using var client = new TestClient();
        client.Initialize();
        foreach (var name in Offered)
        {
            var items = Request(client, "textDocument/completion", "(" + name[..^1])!["items"]!.AsArray();
            var item = items.FirstOrDefault(i => (string?)i!["label"] == name);
            Assert.True(item is not null, $"'{name}' is not offered as a completion");
            Assert.Equal(14, (int?)item!["kind"]);
        }
    }

    [Fact]
    public void EverySpecialFormShowsHowItIsWrittenWhileItIsCalled()
    {
        using var client = new TestClient();
        client.Initialize();
        foreach (var name in Offered)
        {
            var help = Request(client, "textDocument/signatureHelp", $"({name} ");
            Assert.True(help is not null, $"There is no signature help inside a call of '{name}'");
            var labels = help!["signatures"]!.AsArray().Select(s => (string)s!["label"]!).ToList();
            Assert.All(labels, label => Assert.StartsWith($"({name}", label));
        }
    }

    [Fact]
    public void EverySpecialFormOffersTheKeywordsItsSignatureWrites()
    {
        using var client = new TestClient();
        client.Initialize();
        foreach (var name in Evaluator.SpecialForms)
        {
            var keywords = FormHelp.KeywordsIn(Evaluator.SpecialFormOf(name)!.Signature).Where(k => !char.IsUpper(k[1])).ToList();
            if (keywords.Count == 0) continue;
            var labels = Request(client, "textDocument/completion", $"({name} :")!["items"]!.AsArray().Select(i => (string)i!["label"]!).ToList();
            Assert.All(keywords, keyword => Assert.True(labels.Contains(keyword), $"'{keyword}' is not offered in a call of '{name}'"));
        }
    }

    [Theory]
    [InlineData("define", "(define ")]
    [InlineData("lambda", "(lambda ")]
    [InlineData("async-lambda", "(async-lambda ")]
    public void AFormThatCommonLispKeepsIsStillHelpedThere(string name, string call)
    {
        using var client = new TestClient();
        client.Initialize();
        const string require = "(require lispish.common-lisp)\n";
        client.Open(Uri, require + call);
        JsonNode? Ask(string method, int character) => client.Request(method, new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(1, character)
        })["result"];

        var help = Ask("textDocument/signatureHelp", call.Length);
        Assert.StartsWith($"({name}", (string)help!["signatures"]![0]!["label"]!);
        Assert.Contains(name, (string)Ask("textDocument/hover", 2)!["contents"]!["value"]!);
        Assert.Contains(Ask("textDocument/completion", call.Length - 2)!["items"]!.AsArray(),
            item => (string?)item!["label"] == name);
    }

    [Fact]
    public void EveryMemberFormIsOfferedInItsBody()
    {
        using var client = new TestClient();
        client.Initialize();
        foreach (var (body, members) in FormHelp.Bodies)
        {
            var labels = Request(client, "textDocument/completion", $"({body} X (")!["items"]!.AsArray().Select(i => (string)i!["label"]!).ToList();
            Assert.All(members, member => Assert.True(labels.Contains(member.Head), $"'{member.Head}' is not offered in a '{body}'"));

            foreach (var member in members.Where(m => !m.Head.StartsWith(':')))
            {
                var help = Request(client, "textDocument/signatureHelp", $"({body} X ({member.Head} ");
                Assert.True(help is not null, $"There is no signature help for '{member.Head}' in a '{body}'");
                Assert.Equal(member.Signature, (string?)help!["signatures"]![0]!["label"]);
            }
        }
    }
}
