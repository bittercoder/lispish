namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class ProblemHoverTests
{
    private const string Uri = "file:///a.lsp";

    private static string? HoverAt(string text, int line, int character)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        var result = client.Request("textDocument/hover", new System.Text.Json.Nodes.JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, character)
        })["result"];
        return (string?)result?["contents"]?["value"];
    }

    [Fact]
    public void AWrongValueIsLaidOutInParts()
    {
        var hover = HoverAt("(first 5)", 0, 7);

        Assert.Equal("""
            **`coll` must be a sequence or nil**

            Found
            ```lispish
            5
            ```

            Wanted
            ```lispish
            (or Seq nil)
            ```
            """, hover);
    }

    [Fact]
    public void AWrongCountSaysHowTheFunctionIsCalled()
    {
        var hover = HoverAt("(defn brew [(cups :type Integer)] cups)\n(brew)", 1, 1)!;

        Assert.Contains("**`brew` takes 1 argument, not 0**", hover);
        Assert.Contains("(brew (cups :type Integer))\n```", hover);
    }

    [Fact]
    public void TheNarrowestProblemIsFirst()
    {
        var hover = HoverAt("(defn one [a] a)\n(one (first 5) 2)", 1, 12)!;

        Assert.True(hover.IndexOf("`coll` must be", StringComparison.Ordinal)
            < hover.IndexOf("`one` takes 1 argument", StringComparison.Ordinal));
    }

    [Fact]
    public void WhatTheNameIsFollowsTheProblem()
    {
        var hover = HoverAt("(first 5)", 0, 2)!;

        Assert.DoesNotContain("Wanted", hover);
        Assert.Contains("(first coll)", hover);
    }

    [Fact]
    public void ThereIsNothingMoreWhereNothingIsWrong() => Assert.Null(HoverAt("(first [5])", 0, 8));
}
