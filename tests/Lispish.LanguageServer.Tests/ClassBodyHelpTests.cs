using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ClassBodyHelpTests
{
    private const string Uri = "file:///a.lsp";

    // The cursor is where the | is.
    private static (string Text, int Line, int Character) Split(string textWithCursor)
    {
        var offset = textWithCursor.IndexOf('|');
        var text = textWithCursor.Remove(offset, 1);
        return (text, text[..offset].Count(c => c == '\n'), offset - (text[..offset].LastIndexOf('\n') + 1));
    }

    private static JsonArray Items(string textWithCursor)
    {
        var (text, line, character) = Split(textWithCursor);
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, character)
        })["result"]!["items"]!.AsArray();
    }

    private static List<string> Labels(string textWithCursor) => [.. Items(textWithCursor).Select(i => (string)i!["label"]!)];

    private static JsonNode? Help(string textWithCursor)
    {
        var (text, line, character) = Split(textWithCursor);
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client.Request("textDocument/signatureHelp", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, character)
        })["result"];
    }

    [Fact]
    public void AClassBodyOffersTheFormsOfItsMembers()
    {
        var labels = Labels("(defclass MyClass (|");
        Assert.Equal(["constructor", "event", "field", "method", "property", "static", ":extends", ":implements", ":meta"], labels.Order(StringComparer.Ordinal).OrderBy(l => l.StartsWith(':')));
        Assert.DoesNotContain("map", labels);
    }

    [Fact]
    public void WhatIsTypedNarrowsTheForms()
    {
        Assert.Equal(["method"], Labels("(defclass MyClass (me|"));
        Assert.Equal(["property"], Labels("(defclass MyClass (method Foo [this] void 1)\n  (pro|"));
    }

    [Fact]
    public void EachFormIsDescribedByHowItIsWritten()
    {
        var method = Items("(defclass MyClass (me|").Single();
        Assert.Equal(14, (int?)method!["kind"]); // keyword
        var resolved = (string?)method["data"]?["name"];
        Assert.Equal("method", resolved);
    }

    [Theory]
    [InlineData("(defrecord R [a] (:members (method Show [this |")]
    [InlineData("(defunion U (a) (:members (method Show [this |")]
    public void AMemberOfAClauseSaysHowItsParametersAreWritten(string text) =>
        Assert.StartsWith("[this parameter...]", (string?)Help(text)!["signatures"]![0]!["label"]);

    [Fact]
    public void TheMembersOfARecordAreOffered() =>
        Assert.Contains("method", Labels("(defrecord R [a] (:members (me|"));

    [Fact]
    public void ABaseClassClauseOffersTheSameForms() =>
        Assert.Contains("property", Labels("(defclass MyClass (:extends Base (pr|"));

    [Fact]
    public void InterfaceAndReifyBodiesOfferTheirsToo()
    {
        Assert.Contains(":extends", Labels("(definterface IShape (|"));
        Assert.Contains("property", Labels("(definterface IShape (|"));
        Assert.DoesNotContain("method", Labels("(definterface IShape (|"));
        Assert.Contains("method", Labels("(reify (|"));
    }

    [Fact]
    public void OutsideAClassNothingIsOfferedWhereNoNameIsStarted()
    {
        Assert.Empty(Labels("(|"));
        Assert.Empty(Labels("(defn f [] (|"));
    }

    [Fact]
    public void AnExpressionInAMethodBodyOffersNamesNotMemberForms()
    {
        var labels = Labels("(defclass MyClass (method Foo [this] void (ma|");
        Assert.Contains("map", labels);
        Assert.DoesNotContain("method", labels);
    }

    [Fact]
    public void AMembersFormShowsHowItIsWritten()
    {
        var help = Help("(defclass MyClass (method Foo |")!;
        Assert.Equal("(method Name [this parameter...] ReturnType body...)", (string?)help["signatures"]![0]!["label"]);
        Assert.Equal(1, (int?)help["activeParameter"]);
    }

    [Fact]
    public void ASpecialFormShowsHowItIsWritten()
    {
        var help = Help("(if true |")!;
        Assert.Equal("(if test then [else])", (string?)help["signatures"]![0]!["label"]);
        Assert.Equal(1, (int?)help["activeParameter"]);
        Assert.Equal(2, (int?)Help("(if true 1 |")!["activeParameter"]);
    }

    [Fact]
    public void ARepeatedPartStaysActive() => Assert.Equal(0, (int?)Help("(do 1 2 3 |")!["activeParameter"]);

    [Fact]
    public void AFormWithSeveralWaysToWriteItShowsTheOneThatFits()
    {
        var plain = Help("(import System.Text|")!;
        Assert.Equal(0, (int?)plain["activeSignature"]);
        var grouped = Help("(import (System.Text |")!;
        Assert.Equal(3, (int?)grouped["activeSignature"]);
        Assert.Equal(4, grouped["signatures"]!.AsArray().Count);
    }

    [Fact]
    public void ACallInsideASpecialFormShowsTheCall()
    {
        var help = Help("(if (+ 1 |")!;
        Assert.StartsWith("(+", (string?)help["signatures"]![0]!["label"]);
    }

    [Fact]
    public void AClassBodyOffersItsFormsAfterASpace()
    {
        var items = Items("(defclass MyClass |");
        var method = items.Single(i => (string?)i!["label"] == "(method");
        Assert.Equal("(method", (string?)method!["textEdit"]!["newText"]);
        Assert.Equal(0, (int?)method["textEdit"]!["range"]!["start"]!["line"]);
        Assert.Equal(18, (int?)method["textEdit"]!["range"]!["start"]!["character"]);
        Assert.Empty(Labels("(if true |"));
    }

    [Fact]
    public void SpaceIsATriggerOfCompletion()
    {
        using var client = new TestClient();
        var result = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!;
        Assert.Contains(" ", result["capabilities"]!["completionProvider"]!["triggerCharacters"]!.AsArray().Select(t => (string?)t));
    }

    [Fact]
    public void WhereATypeIsWrittenOnlyTypesAreOffered()
    {
        var items = Items("(defn incr [x] x)\n(defclass Person)\n(defclass C (property P in|");
        Assert.DoesNotContain("incr", items.Select(i => (string)i!["label"]!));
        Assert.DoesNotContain("inc", items.Select(i => (string)i!["label"]!));
        Assert.Equal(7, (int?)items.Single(i => (string?)i!["label"] == "Int32")!["kind"]);
        var all = Labels("(defn incr [x] x)\n(defclass Person)\n(defclass C (property P |");
        Assert.Contains("Person", all);
        Assert.Contains("String", all);
        Assert.DoesNotContain("incr", all);
        Assert.DoesNotContain("map", all);
        Assert.Contains("map", Labels("(defclass C (property P (ma|"));
    }
}
