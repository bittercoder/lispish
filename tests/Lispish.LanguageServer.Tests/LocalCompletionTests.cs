using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class LocalCompletionTests
{
    private const string Uri = "file:///a.lsp";

    // The suggestions at the |, or at the end: label to kind.
    private static Dictionary<string, int?> Complete(string source)
    {
        var cursor = source.IndexOf('|');
        if (cursor < 0) cursor = source.Length;
        else source = source.Remove(cursor, 1);
        var line = source[..cursor].Count(c => c == '\n');
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, source);
        var items = client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, cursor - (source[..cursor].LastIndexOf('\n') + 1))
        })["result"]!["items"]!.AsArray();
        return items.ToDictionary(i => (string)i!["label"]!, i => (int?)i!["kind"]);
    }

    private const int Variable = 6;

    [Fact]
    public void AFunctionsParametersAreOfferedInItsBody()
    {
        Assert.Equal(Variable, Complete("(define (area radius height) (* ra")["radius"]);
        Assert.Contains("height", Complete("(define (area radius height) (* hei").Keys);
        Assert.Contains("item", Complete("(lambda (acc item) (+ it").Keys);
        Assert.Contains("rest", Complete("(define (f a & rest) (re").Keys);
        Assert.Contains("typed", Complete("(define (f (typed Int32)) (ty").Keys);
    }

    [Fact]
    public void AParameterIsOfferedOnlyWhereItCanBeSeen()
    {
        Assert.DoesNotContain("radius", Complete("(define (area radius) radius)\n(ra").Keys);
        Assert.DoesNotContain("radius", Complete("(define (area radi|us) radius)").Keys); // the name being written is no parameter yet
        Assert.DoesNotContain("radius", Complete("(define (area (ra").Keys);
    }

    [Fact]
    public void ALetsNamesAreOfferedAfterTheirValues()
    {
        var items = Complete("(let (count 0 counter (cou");
        Assert.Contains("count", items.Keys);
        Assert.DoesNotContain("counter", items.Keys); // its value is being written
        Assert.Contains("counter", Complete("(let (count 0 counter 1) (cou").Keys);
        Assert.DoesNotContain("counter", Complete("(let (count 0 counter 1) counter)\n(cou").Keys);
    }

    [Fact]
    public void TheNamesOfLoopsAndClausesAreOffered()
    {
        Assert.Contains("item", Complete("(doseq (item items) (print ite").Keys);
        Assert.Contains("i", Complete("(dotimes (i 3) (print i").Keys);
        Assert.Contains("found", Complete("(if-let (found (lookup 1)) (print fou").Keys);
        Assert.Contains("ex", Complete("(try (work) (catch Exception ex (print e").Keys);
    }

    [Fact]
    public void ADefineInABodyIsOfferedThroughTheBody()
    {
        Assert.Contains("helper", Complete("(define (outer) (define (helper) 1) (hel").Keys);
        Assert.Contains("helper", Complete("(define (outer) (hel|p) (define helper 1))").Keys); // defines are hoisted
    }

    [Fact]
    public void ALocalShadowsAGlobalOfTheSameName()
    {
        var items = Complete("(define (f map) (ma");
        Assert.Equal(Variable, items["map"]);
        Assert.Contains("max", items.Keys);
    }

    [Fact]
    public void WhatIsNearerIsRankedFirst()
    {
        using var client = new TestClient();
        client.Initialize();
        const string text = "(define max-width 1)\n(define (f maxi) (ma";
        client.Open(Uri, text);
        var items = client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(1, 20)
        })["result"]!["items"]!.AsArray();
        var order = items.OrderBy(i => (string)i!["sortText"]!, StringComparer.Ordinal).Select(i => (string)i!["label"]!).ToList();
        Assert.Equal("maxi", order[0]); // a local
        Assert.Equal("max-width", order[1]); // defined in the text
        Assert.True(order.IndexOf("map") > 1); // built in
    }
}

public class MemberLocalCompletionTests
{
    private const string Uri = "file:///a.lsp";

    private static List<string> Labels(string textWithCursor)
    {
        var offset = textWithCursor.IndexOf('|');
        var text = textWithCursor.Remove(offset, 1);
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Request("textDocument/completion", new System.Text.Json.Nodes.JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(text[..offset].Count(c => c == '\n'), offset - (text[..offset].LastIndexOf('\n') + 1))
        })["result"]!["items"]!.AsArray().Select(i => (string)i!["label"]!)];
    }

    [Theory]
    [InlineData("(defclass C (method Scale (this (factor double)) double (* fac|")]
    [InlineData("(defclass C (static Make ((factor double)) C (fac|")]
    [InlineData("(defclass C (constructor (this (factor double)) (fac|")]
    [InlineData("(defclass C (property P int (get (this) (th|")]
    [InlineData("(defclass C (property P int (set (this value) (val|")]
    [InlineData("(defclass C (:implements System.IDisposable (Dispose (this factor) (fac|")]
    [InlineData("(definterface I (Area (this factor) double (fac|")]
    [InlineData("(extend Shape Drawable (draw (this factor) (fac|")]
    [InlineData("(define o (reify (method Scale (this factor) double (fac|")]
    public void AMembersParametersAreOfferedInItsBody(string text)
    {
        var typed = text[(text.LastIndexOf('(') + 1)..^1];
        var want = typed switch { "th" => "this", "val" => "value", _ => "factor" };
        Assert.Contains(want, Labels(text));
    }
}
