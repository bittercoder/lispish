using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ParameterTypeActionTests
{
    private static string? Declared(string text, int line = 0) =>
        Refactorings.At(text, line, 1).Titled("Declare ") is { } action ? Refactorings.Apply(text, action) : null;

    [Fact]
    public void WhatTheBodyAsksOfEachParameterIsDeclared()
    {
        const string text = "(defrecord Point [(x :type Integer) (label :type String)])\n(defn f [a b c]\n  [(Point a b) c])";
        Assert.Equal("(defrecord Point [(x :type Integer) (label :type String)])\n(defn f [(a :type Integer) (b :type String) c]\n  [(Point a b) c])",
            Declared(text, 1));
    }

    [Fact]
    public void TheTitleNamesWhatIsDeclared() =>
        Assert.Equal("Declare a as Integer",
            (string?)Refactorings.At("(defn g [(n :type Integer)] n)\n(defn f [a] (g a))", 1, 7).Titled("Declare ")!["title"]);

    [Fact]
    public void TheNarrowerOfTwoDemandsIsDeclared() =>
        Assert.Equal("(defn g [(n :type Number)] n)\n(defn h [(n :type Integer)] n)\n(defn f [(a :type Integer)] [(g a) (h a)])",
            Declared("(defn g [(n :type Number)] n)\n(defn h [(n :type Integer)] n)\n(defn f [a] [(g a) (h a)])", 2));

    [Theory]
    [InlineData("(defn f [a] a)")]                                                        // nothing asks anything
    [InlineData("(defn g [(n :type Integer)] n)\n(defn h [(s :type String)] s)\n(defn f [a] [(g a) (h a)])")] // no one type
    [InlineData("(defn g [(n :type Integer)] n)\n(defn f [a] (if (string? a) a (g a)))")] // tested
    [InlineData("(defn g [(n :type Integer)] n)\n(defn f [a] (set! a 1) (g a))")]          // assigned
    [InlineData("(defn g [(n :type Integer)] n)\n(defn f [a] (let [a 1] (g a)))")]         // another a
    [InlineData("(defn g [(n :type Integer)] n)\n(defn f [a] (if a (g a) 0))")]            // tested by itself
    [InlineData("(defn g [(n :type Integer)] n)\n(defn f [a] (and a (g a)))")]
    [InlineData("(defn g [(n :type Integer)] n)\n(defn f [flag a] (if flag (g a) a))")]   // only sometimes
    [InlineData("(defn g [(n :type Integer)] n)\n(defn f [a] (fn [] (g a)))")]
    public void NothingIsOfferedWhereTheTypeIsNotSettled(string text) =>
        Assert.Null(Declared(text, text.Split('\n').Length - 1));

    [Fact]
    public void AThreadedValueIsAsked() =>
        Assert.Equal("(defn g [(n :type Integer)] n)\n(defn f [(a :type Integer)] (-> a g))",
            Declared("(defn g [(n :type Integer)] n)\n(defn f [a] (-> a g))", 1));

    [Fact]
    public void ATypeThatThisFileCannotNameIsNotWritten()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open("file:///m.lsp", "(module m (export g Order))\n(defrecord Order [(id :type Integer)])\n(defn g [(o :type Order)] o)");
        client.Open("file:///a.lsp", "(require \"m.lsp\" :refer (g))\n(defn f [a] (g a))");
        var actions = client.Request("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = TestClient.Uri("file:///a.lsp"),
            ["range"] = new JsonObject { ["start"] = TestClient.Position(1, 1), ["end"] = TestClient.Position(1, 1) },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() }
        })["result"]!.AsArray();
        Assert.Null(actions.Titled("Declare "));
    }
}
