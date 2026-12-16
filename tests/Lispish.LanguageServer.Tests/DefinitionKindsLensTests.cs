using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>Code lens and call hierarchy for generic functions and their methods, redefinitions, records and macros.</summary>
public class DefinitionKindsLensTests
{
    private const string Uri = "file:///a.lsp";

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

    private static JsonNode Prepare(TestClient client, int line, int character) =>
        client.Request("textDocument/prepareCallHierarchy", At(line, character))["result"]![0]!;

    private static JsonArray Incoming(TestClient client, JsonNode item) =>
        client.Request("callHierarchy/incomingCalls", new JsonObject { ["item"] = item.DeepClone() })["result"]!.AsArray();

    private static JsonArray Outgoing(TestClient client, JsonNode item) =>
        client.Request("callHierarchy/outgoingCalls", new JsonObject { ["item"] = item.DeepClone() })["result"]!.AsArray();

    private static List<string?> Titles(TestClient client) =>
        [.. client.Request("textDocument/codeLens", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!.AsArray()
            .Select(l => (string?)client.Request("codeLens/resolve", l!.DeepClone())["result"]!["command"]!["title"])];

    [Fact]
    public void TheMethodsOfAGenericFunctionAreNotCountedAsReferencesToIt()
    {
        using var client = Open("(defgeneric area (s))\n(defmethod area ((x int)) 1)\n(defmethod area ((x string)) 2)\n(area 1)");
        Assert.Equal(["1 reference"], Titles(client));
    }

    [Fact]
    public void AMethodIsACallerOfWhatItsBodyCalls()
    {
        using var client = Open("(define (helper x) x)\n(defgeneric area (s))\n(defmethod area ((x int)) (helper x))");
        var caller = Assert.Single(Incoming(client, Prepare(client, 0, 10)))!["from"]!;
        Assert.Equal("area", (string?)caller["name"]);
        Assert.Equal(6, (int?)caller["kind"]);
        Assert.Equal(2, (int?)caller["selectionRange"]!["start"]!["line"]);
    }

    [Fact]
    public void OutgoingCallsOfAMethodAreThoseOfThatMethodAlone()
    {
        const string text = "(define (one) 1)\n(define (two) 2)\n(defgeneric area (s))\n(defmethod area ((x int)) (one))\n(defmethod area ((x string)) (two))";
        using var client = Open(text);
        var second = Assert.Single(Incoming(client, Prepare(client, 1, 10)))!["from"]!;
        Assert.Equal(4, (int?)second["selectionRange"]!["start"]!["line"]);
        Assert.Equal("two", (string?)Assert.Single(Outgoing(client, second))!["to"]!["name"]);
    }

    [Fact]
    public void EachDefinitionOfARedefinedFunctionHasItsOwnOutgoingCalls()
    {
        using var client = Open("(define (a) 1)\n(define (b) 2)\n(define (f) (a))\n(define (f) (b))");
        var second = Assert.Single(Incoming(client, Prepare(client, 1, 10)))!["from"]!;
        Assert.Equal(3, (int?)second["selectionRange"]!["start"]!["line"]);
        Assert.Equal("b", (string?)Assert.Single(Outgoing(client, second))!["to"]!["name"]);
    }

    [Fact]
    public void ARecordConstructorIsInTheCallHierarchy()
    {
        using var client = Open("(defrecord Point (x y))\n(define (make) (Point 1 2))");
        var point = Prepare(client, 1, 17);
        Assert.Equal("Point", (string?)point["name"]);
        Assert.Equal(23, (int?)point["kind"]);
        Assert.Equal("make", (string?)Assert.Single(Incoming(client, point))!["from"]!["name"]);
        var make = Prepare(client, 1, 10);
        Assert.Equal("Point", (string?)Assert.Single(Outgoing(client, make))!["to"]!["name"]);
    }

    [Fact]
    public void AMacroIsInTheCallHierarchyAndHasReferenceLens()
    {
        using var client = Open("(defmacro twice (form) (list 'do form form))\n(define (f) (twice (print 1)))");
        var twice = Prepare(client, 0, 12);
        Assert.Equal("f", (string?)Assert.Single(Incoming(client, twice))!["from"]!["name"]);
        Assert.Equal("1 reference", Titles(client)[0]);
    }
}
