using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>Editing help for def, defn, fn and binding vectors.</summary>
[LooseByDefault]
public class NewSyntaxTests
{
    private const string Uri = "file:///a.lsp";

    private static JsonNode Ask(string method, string source)
    {
        var cursor = source.IndexOf('^');
        if (cursor >= 0) source = source.Remove(cursor, 1);
        else cursor = 0;
        var line = source[..cursor].Count(c => c == '\n');
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, source);
        return client.Request(method, new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, cursor - (source[..cursor].LastIndexOf('\n') + 1))
        })["result"]!;
    }

    [Theory]
    [InlineData("(def total 1) (println @to^tal)")]
    [InlineData("(def total 1) `(println ~to^tal)")]
    [InlineData("(def total 1) `(println ~@to^tal)")]
    [InlineData("(def total 1) [to^tal]")]
    [InlineData("(def total 1) {:a to^tal}")]
    public void ANameAfterAPrefixOrInABracketGoesToItsDefinition(string source)
    {
        var found = Ask("textDocument/definition", source);
        var location = found is JsonArray all ? all[0]! : found;

        Assert.Equal(5, (int)location["range"]!["start"]!["character"]!);
    }

    private static List<JsonNode> Diagnostics(string source)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, source);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray().Select(d => d!)];
    }

    [Theory]
    [InlineData("(def total 1)", "total", 13)]
    [InlineData("(def f (fn [a] a))", "f", 12)]
    [InlineData("(def f (fn-async [a] a))", "f", 12)]
    [InlineData("(defn area \"Doc.\" [r] r)", "area", 12)]
    [InlineData("(defn-async load [r] r)", "load", 12)]
    public void TheOutlineHasTheDefinition(string source, string name, int kind)
    {
        var symbol = Assert.Single(Ask("textDocument/documentSymbol", source).AsArray());

        Assert.Equal((name, kind), ((string)symbol!["name"]!, (int)symbol["kind"]!));
    }

    [Theory]
    [InlineData("(defn area [radius height] (* rad^", "radius")]
    [InlineData("(defn area \"doc\" [radius] (* rad^", "radius")]
    [InlineData("(fn [acc item] (+ it^", "item")]
    [InlineData("(let [count 0 counter 1] (cou^", "counter")]
    [InlineData("(doseq [item items] (print ite^", "item")]
    [InlineData("(if-let [found (lookup 1)] (print fou^", "found")]
    [InlineData("(using [reader (open)] (rea^", "reader")]
    [InlineData("(defn outer [] (hel^) (defn helper [] 1))", "helper")]
    [InlineData("(defn outer [] (def helper 1) (hel^", "helper")]
    [InlineData("(def total 1)\n(tot^", "total")]
    public void LocalsAreOffered(string source, string name) => Assert.Contains(
        name, Ask("textDocument/completion", source)["items"]!.AsArray().Select(i => (string)i!["label"]!));

    [Theory]
    [InlineData("(defn add [a b] a)\n(add 1 ^)")]
    [InlineData("(defn add \"Adds.\" [a b] a)\n(add 1 ^)")]
    [InlineData("(def add (fn [a b] a))\n(add 1 ^)")]
    [InlineData("(define (add a b) a)\n(add 1 ^)")]
    [InlineData("(defn-async add [a b] a)\n(add 1 ^)")]
    [InlineData("(defmacro add [a b] a)\n(add 1 ^)")]
    public void SignatureHelpShowsTheParameters(string source)
    {
        var help = Ask("textDocument/signatureHelp", source);

        Assert.StartsWith("(add a b)", (string)help["signatures"]![0]!["label"]!);
        Assert.Equal(1, (int)help["activeParameter"]!);
    }

    [Theory]
    [InlineData("(defn-async handle [x] (await (delay-async 1)) x)\n(defn-async run [] (handle 1))")]
    [InlineData("(defn-async handle [x] x)\n(def run (fn-async [] (handle 1)))")]
    public void ADroppedTaskIsAWarning(string source) =>
        Assert.Equal(["unawaited-task"], Diagnostics(source).Select(d => (string)d["code"]!));

    [Theory]
    [InlineData("(defn f [] (await (delay-async 1)))\n(f)")]
    [InlineData("(defn-async f [] ((fn [] (await (delay-async 1)))))\n(f)")]
    public void AnAwaitInAPlainFunctionIsReported(string source) => Assert.Contains(
        "this waits, and the function around it cannot",
        (string)Assert.Single(Diagnostics(source))["message"]!);

    [Theory]
    [InlineData("(defn-async f [] (await (delay-async 1)))\n(f)")]
    [InlineData("(def f (fn-async [a] (await (delay-async a))))\n(f 1)")]
    [InlineData("(defn f [a &optional (b 1)] (+ a b))\n(f 1 2)")]
    [InlineData("(let [f (fn [a] a)] (f 1))")]
    [InlineData("(defn f [count map] (list count map))\n(f 1 2)")]
    [InlineData("(def f (fn [first &optional (count 1)] (list first count)))\n(f 1 2)")]
    public void SoundCodeHasNoDiagnostics(string source) => Assert.Empty(Diagnostics(source));

    [Theory]
    [InlineData("(defn f [a] a)\n(f 1 2)", "The function f takes 1 argument but is given 2")]
    [InlineData("(def f (fn [a b] a))\n(f 1)", "The function f takes 2 arguments but is given 1")]
    public void AWrongCountIsAWarning(string source, string message) =>
        Assert.Equal(message, (string)Assert.Single(Diagnostics(source))["message"]!);
}

public class MacroTemplateBracketTests
{
    private const string Uri = "file:///a.lsp";

    private static List<JsonNode> Diagnostics(string source)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, source);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray().Select(d => d!)];
    }

    [Theory]
    [InlineData("(defmacro m [x] `(println [inc ~x 2 3])) (m 1)")]
    [InlineData("(defmacro m [x] `(let [y ~x] y)) (m 1)")]
    [InlineData("(defmacro m [x] `(println {inc ~x} #{inc ~x 2 3})) (m 1)")]
    [InlineData("(defmacro m [x] `(println @(atom ~x))) (m 1)")]
    public void AVectorOrDerefInATemplateStaysOne(string text) => Assert.Empty(Diagnostics(text).Select(d => (string)d["message"]!));

    private static string? Expansion(string source)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, source);
        client.Notification("textDocument/publishDiagnostics");
        return client.Server.LastExpansion;
    }

    [Theory]
    [InlineData("(defmacro m [x] `(println @(atom ~x))) (m 1)", "(println @(atom 1))")]
    [InlineData("(defmacro m [x] `(println @~x @total)) (m cell)", "(println @cell @total)")]
    public void ADerefInATemplateIsInItsExpansion(string source, string expected) => Assert.EndsWith(expected, Expansion(source));

    [Fact]
    public void AQuotedUnquoteIsNotSeenThrough() => Assert.Null(Expansion("(defmacro m [x] `(println '~x)) (m a)"));
}
