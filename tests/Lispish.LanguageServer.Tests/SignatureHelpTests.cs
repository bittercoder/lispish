using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class SignatureHelpTests
{
    private const string Uri = "file:///a.lsp";

    // The cursor is where the | is.
    private static JsonNode? Help(string textWithCursor, TestClient? client = null, string uri = Uri)
    {
        var offset = textWithCursor.IndexOf('|');
        var text = textWithCursor.Remove(offset, 1);
        var line = text[..offset].Count(c => c == '\n');
        var character = offset - (text[..offset].LastIndexOf('\n') + 1);
        var own = client is null;
        client ??= new TestClient();
        try
        {
            if (own) client.Initialize();
            client.Open(uri, text);
            return client.Request("textDocument/signatureHelp", new JsonObject
            {
                ["textDocument"] = TestClient.Uri(uri),
                ["position"] = TestClient.Position(line, character)
            })["result"];
        }
        finally
        {
            if (own) client.Dispose();
        }
    }

    [Fact]
    public void TheCapabilityIsAdvertisedWithItsTriggers()
    {
        using var client = new TestClient();
        var result = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!;
        var triggers = result["capabilities"]!["signatureHelpProvider"]!["triggerCharacters"]!.AsArray().Select(t => (string?)t);
        Assert.Equal([" ", "("], triggers);
    }

    [Fact]
    public void ALocalFunctionShowsItsParameters()
    {
        var help = Help("(define (add a b) (+ a b))\n(add |)")!;
        var signature = help["signatures"]![0]!;
        Assert.Equal("(add a b)", (string?)signature["label"]);
        var label = (string)signature["label"]!;
        Assert.Equal(["a", "b"], signature["parameters"]!.AsArray().Select(p => label[(int)p!["label"]![0]!..(int)p["label"]![1]!]));
        Assert.Equal(0, (int?)help["activeParameter"]);
    }

    [Theory]
    [InlineData("(define (add a b) 1)\n(add 1 |)", 1)]
    [InlineData("(define (add a b) 1)\n(add 1|)", 0)]
    [InlineData("(define (add a b) 1)\n(add (+ 1 2) |)", 1)]
    [InlineData("(define (add a b) 1)\n(add \"a b\" |)", 1)]
    [InlineData("(define (add a b) 1)\n(add 1 ; two words\n |)", 1)]
    public void TheActiveParameterFollowsTheArgumentPosition(string text, int active) =>
        Assert.Equal(active, (int?)Help(text)!["activeParameter"]);

    [Fact]
    public void TheInnermostCallWins()
    {
        var help = Help("(define (add a b) 1)\n(define (neg a) 1)\n(add (neg |) 2)")!;
        Assert.Equal("(neg a)", (string?)help["signatures"]![0]!["label"]);
    }

    [Fact]
    public void ARestParameterStaysActive()
    {
        var help = Help("(reduce + 0 1 2 3 |)")!;
        Assert.Equal("(reduce f x & more)", (string?)help["signatures"]![0]!["label"]);
        Assert.Equal(2, (int?)help["activeParameter"]); // "& more" is one parameter
    }

    [Fact]
    public void ABuiltInFunctionShowsItsParameters()
    {
        var help = Help("(reduce |")!;
        Assert.Equal("(reduce f x & more)", (string?)help["signatures"]![0]!["label"]);
    }

    [Fact]
    public void AMacroShowsItsParameters()
    {
        var help = Help("(defmacro twice (form) form)\n(twice |)")!;
        Assert.Equal("(twice form)", (string?)help["signatures"]![0]!["label"]);
    }

    [Fact]
    public void ALambdaDefinitionShowsItsParameters()
    {
        var help = Help("(define f (lambda (x y) x))\n(f 1 |)")!;
        Assert.Equal("(f x y)", (string?)help["signatures"]![0]!["label"]);
        Assert.Equal(1, (int?)help["activeParameter"]);
    }

    [Fact]
    public void AnImportedFunctionShowsItsParameters()
    {
        using var ws = new TempWorkspace(("mod.lsp", "(module m (export shout))\n(define (shout s times) s)\n"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        var help = Help("(require m :as x :refer (shout))\n(shout \"a\" |)", client, ws.UriOf("user.lsp"))!;
        Assert.Equal("(shout s times)", (string?)help["signatures"]![0]!["label"]);
        Assert.Equal(1, (int?)help["activeParameter"]);
    }

    [Fact]
    public void AQualifiedImportShowsItsParameters()
    {
        using var ws = new TempWorkspace(("mod.lsp", "(module m (export shout))\n(define (shout s times) s)\n"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        var help = Help("(require m :as x)\n(x/shout 1 |)", client, ws.UriOf("user.lsp"))!;
        Assert.Equal("(shout s times)", (string?)help["signatures"]![0]!["label"]);
    }

    [Theory]
    [InlineData("(map |", "(map f coll & colls)")]
    [InlineData("(filter even? |", "(filter pred coll)")]
    [InlineData("(take |", "(take n coll)")]
    [InlineData("(cons 1 |", "(cons x coll)")]
    [InlineData("(+ 1 |", "(+ & numbers)")]
    [InlineData("(- 1 |", "(- x & more)")]
    [InlineData("(< 1 |", "(< x & more)")]
    [InlineData("(apply + |", "(apply f & args)")]
    [InlineData("(pair 1 |", "(pair first second)")]
    [InlineData("(int |", "(int x)")]
    public void ACSharpBuiltInShowsParametersFromCoreLsp(string text, string label)
    {
        var help = Help(text)!;
        Assert.Equal(label, (string?)help["signatures"]![0]!["label"]);
    }

    [Fact]
    public void ARestParameterOfACSharpBuiltInStaysActive() =>
        Assert.Equal(1, (int?)Help("(- 1 2 3 4 |")!["activeParameter"]);

    [Theory]
    [InlineData("(define x 1)\n|")]
    [InlineData("(unknown-thing 1 |)")]
    [InlineData("(define (f a) 1)\n(f| 1)")] // on the name itself
    [InlineData("(define (f a) 1)\n\"(f |)\"")] // in a string
    [InlineData("(define (f a) 1)\n; (f |)")] // in a comment
    [InlineData("(define x 1)\n(x |)")] // a variable is not a function
    public void NoHelpWhereThereIsNoCall(string text) => Assert.Null(Help(text));

    [Fact]
    public void ADotNetMethodOfAChainShowsEachOverloadAndTheOneThatFits()
    {
        var help = Help("(let (s \"abc\") (s?.Substring 1 |")!;
        var signatures = help["signatures"]!.AsArray().Select(x => (string?)x!["label"]).ToList();
        Assert.Contains("(Substring startIndex:Int32)", signatures);
        Assert.Contains("(Substring startIndex:Int32 length:Int32)", signatures);
        Assert.Equal("(Substring startIndex:Int32 length:Int32)", signatures[(int)help["activeSignature"]!]);
        Assert.Equal(1, (int?)help["activeParameter"]);
    }

    [Theory]
    [InlineData("(System.Math.CopySign.TryFormat |")]
    [InlineData("(?System.Math:Max |")]
    [InlineData("($ \"{(System.Math.Max |")]
    public void ADotNetMethodHasHelpHoweverItIsWritten(string text) =>
        Assert.NotNull(Help(text));
}
