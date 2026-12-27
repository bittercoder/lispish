using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ReaderFunctionTests
{
    private const string Uri = "file:///a.lsp";

    private static List<JsonNode> Of(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray().Select(d => d!)];
    }

    [Theory]
    [InlineData("(map #(+ % 1) [1 2])")]
    [InlineData("(def n 2)\n(map #(+ %1 %2 n) [1], [2])")]
    [InlineData("(map #(list %&) [1])")]
    [InlineData("(map #($ \"<{%}>\") [1])")]
    [InlineData("(defmacro m [] `(map #(inc %) [1]))\n(m)")]
    [InlineData("(map #(str %.Length %?.Length) [\"a\"])")]
    [InlineData("(map #($ \"{%.Length}\") [\"a\"])")]
    public void NothingIsSaidOfAGoodFunction(string text) => Assert.Empty(Of(text));

    [Theory]
    [InlineData("(map #(misspelt %) [1])", "undefined-symbol", 7)]
    [InlineData("(map #(inc % 2) [1])", "arity", 6)]
    [InlineData("(map, #(inc % 2), [1])", "arity", 7)]
    public void WhatIsInsideAFunctionIsChecked(string text, string code, int column)
    {
        var found = Assert.Single(Of(text), d => ((string?)d["code"])!.Contains(code));

        Assert.Equal(column, (int?)found["range"]!["start"]!["character"]);
    }

    [Fact]
    public void AnArgumentCannotBeRenamed()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(map #(inc %) [1])");

        var answer = client.Request("textDocument/rename", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = Uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = 11 },
            ["newName"] = "x"
        });

        Assert.Contains("cannot be renamed", answer.ToJsonString());
    }

    [Fact]
    public void ADerefAfterACommaIsOneArgument() =>
        Assert.Single(Of("(defn f [a b] [a b])\n(def x (atom 1))\n(f ,@x)"), d => ((string?)d["code"])!.Contains("arity"));
}
