using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>Arity checks and inlay hints for names defined more than once, and by forms other than define.</summary>
public class DefinitionKindsTests
{
    private const string Uri = "file:///a.lsp";

    private static List<string> Arity(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (string?)d!["code"] == "wrong-arity").Select(d => (string)d!["message"]!)];
    }

    private static List<string> Hints(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Request("textDocument/inlayHint", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject { ["start"] = TestClient.Position(0, 0), ["end"] = TestClient.Position(1000, 0) }
        })["result"]!.AsArray().Select(h => (string)h!["label"]!)];
    }

    // ---- a name defined more than once: the evaluator keeps the last, and a call may run before or after each

    [Fact]
    public void ARedefinedFunctionAcceptsTheArityOfAnyOfItsDefinitions()
    {
        const string defs = "(define (f a) a)\n(define (f a b) a)\n";
        Assert.Empty(Arity(defs + "(f 1)\n(f 1 2)"));
        Assert.Equal("'f' takes 1 or 2 arguments but is given 3", Assert.Single(Arity(defs + "(f 1 2 3)")));
    }

    [Fact]
    public void ARedefinedFunctionHintsFromTheDefinitionThatTakesThatManyArguments()
    {
        const string defs = "(define (f a) a)\n(define (f x y) x)\n";
        Assert.Equal(["a:"], Hints(defs + "(f 1)"));
        Assert.Equal(["x:", "y:"], Hints(defs + "(f 1 2)"));
        Assert.Empty(Hints(defs + "(f 1 2 3)"));
    }
}
