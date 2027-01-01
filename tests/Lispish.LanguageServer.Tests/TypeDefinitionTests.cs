using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class TypeDefinitionTests
{
    private const string Uri = "file:///a.lsp";

    // The lines that the type of what is at a place is declared on.
    private static int[] Lines(string text, int line, int character)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Request("textDocument/typeDefinition", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, character)
        })["result"]!.AsArray().Select(l => (int)l!["range"]!["start"]!["line"]!)];
    }

    [Fact]
    public void TheCapabilityIsAdvertised()
    {
        using var client = new TestClient();
        var capabilities = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!;
        Assert.True((bool?)capabilities["typeDefinitionProvider"]);
    }

    private const string Orders =
        "(defrecord Order [(id :type Integer)])\n(defunion Shape (circle (r :type Double)) (sq (s :type Double)))\n";

    [Theory]
    [InlineData("(defn f [(o :type Order)] o)", 26, 0)]
    [InlineData("(defn f [(o :type Order)] o)", 10, 0)]       // the parameter itself
    [InlineData("(def o (Order 1))\no", 0, 0)]               // worked out
    [InlineData("(defn f [(s :type Shape)] s)", 26, 1)]
    [InlineData("(def all [(Order 1)])\nall", 0, 0)]         // the items of a vector
    public void GoesToWhereTheTypeIsDeclared(string code, int character, int declaredOn)
    {
        var last = code.Split('\n').Length - 1;
        Assert.Equal([declaredOn], Lines(Orders + code, 2 + last, character));
    }

    [Fact]
    public void AnExpressionHasATypeToo() => Assert.Equal([0], Lines(Orders + "(Order 1)", 2, 0));

    [Fact]
    public void AnOptionalTypeGoesToTheType() =>
        Assert.Equal([0], Lines(Orders + "(defn f [(o :type (or Order nil))] o)", 2, 35));

    [Fact]
    public void ABuiltInTypeHasNowhereToGo() => Assert.Empty(Lines("(def n 1)\nn", 1, 0));
}
