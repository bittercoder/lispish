using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class SemanticTokensTests
{
    private const string Uri = "file:///a.lsp";

    private static string[] Tokens(string text, string method = "textDocument/semanticTokens/full", JsonObject? range = null, TestClient? existing = null, string uri = Uri)
    {
        var client = existing ?? new TestClient();
        try
        {
            var init = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!["semanticTokensProvider"]!["legend"]!;
            var types = init["tokenTypes"]!.AsArray().Select(t => (string)t!).ToArray();
            var modifiers = init["tokenModifiers"]!.AsArray().Select(t => (string)t!).ToArray();
            client.Open(uri, text);
            var parameters = new JsonObject { ["textDocument"] = TestClient.Uri(uri) };
            if (range is not null) parameters["range"] = range;
            var data = client.Request(method, parameters)["result"]!["data"]!.AsArray().Select(d => (int)d!).ToArray();
            var result = new List<string>();
            int line = 0, character = 0;
            for (var i = 0; i < data.Length; i += 5)
            {
                if (data[i] > 0) (line, character) = (line + data[i], 0);
                character += data[i + 1];
                var mods = modifiers.Where((_, bit) => (data[i + 4] & (1 << bit)) != 0).Select(m => "+" + m);
                result.Add($"{line}:{character}:{data[i + 2]} {types[data[i + 3]]}{string.Concat(mods)}");
            }

            return [.. result];
        }
        finally
        {
            if (existing is null) client.Dispose();
        }
    }

    [Fact]
    public void TheLegendIsAdvertised()
    {
        using var client = new TestClient();
        var provider = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!["semanticTokensProvider"]!;
        var types = provider["legend"]!["tokenTypes"]!.AsArray().Select(t => (string?)t).ToArray();
        foreach (var expected in new[] { "function", "macro", "variable", "parameter", "type", "keyword", "string", "number", "comment", "property" })
            Assert.Contains(expected, types);
        Assert.Equal(true, (bool?)provider["full"]);
        Assert.Equal(true, (bool?)provider["range"]);
    }

    [Fact]
    public void ATypeAndItsMemberAreToldApart() =>
        Assert.Equal(
            ["0:1:11 type", "0:13:3 function", "0:17:11 type", "0:29:2 property"],
            Tokens("(System.Math:Abs System.Math:PI)"));

    [Fact]
    public void AShortTypeNameIsAType() =>
        Assert.Equal(["0:1:4 type", "0:6:3 function"], Tokens("(Math:Max 1 2)").Take(2));

    [Fact]
    public void AMemberTypeAndMemberAreTokensWhileTheTextDoesNotParse() =>
        Assert.Contains("0:1:4 type", Tokens("(Math:Max 1"));

    [Fact]
    public void ADefinitionsParametersAndUsesAreTold() =>
        Assert.Equal(
            [
                "0:1:6 keyword", "0:9:3 function+declaration", "0:13:1 parameter+declaration", "0:15:1 parameter+declaration",
                "0:19:1 function+defaultLibrary", "0:21:1 parameter", "0:23:1 parameter"
            ],
            Tokens("(define (add a b) (+ a b))"));

    [Fact]
    public void LetNamesAreVariables() =>
        Assert.Equal(
            ["0:1:3 keyword", "0:6:1 variable+declaration", "0:8:1 number", "0:11:1 variable"],
            Tokens("(let (x 1) x)"));

    [Fact]
    public void StringsNumbersKeywordsAndCommentsAreTold() =>
        Assert.Equal(
            ["0:1:1 function", "0:3:5 string", "0:9:2 number", "0:12:4 property", "0:18:6 comment", "1:0:3 keyword"],
            Tokens("(f \"a b\" 42 :key) ; note\nnil"));

    [Fact]
    public void AStringOverSeveralLinesIsOneTokenForEachLine() =>
        Assert.Equal(["0:0:3 string", "1:0:3 string"], Tokens("\"ab\ncd\""));

    [Fact]
    public void ADefinedMacroIsAMacroWhereverItIsUsed() =>
        Assert.Equal(
            ["0:1:8 keyword", "0:10:5 macro+declaration", "0:17:1 parameter+declaration", "0:20:1 parameter", "1:1:5 macro", "1:7:1 number"],
            Tokens("(defmacro twice (f) f)\n(twice 1)"));

    [Fact]
    public void ABuiltInMacroAndFunctionAreDefaultLibrary()
    {
        var tokens = Tokens("(when true (reduce + 0 nil))");
        Assert.Contains("0:1:4 macro+defaultLibrary", tokens);
        Assert.Contains("0:12:6 function+defaultLibrary", tokens);
    }

    [Fact]
    public void GlobalVariablesAndTypesAreTold() =>
        Assert.Equal(
            ["0:1:6 keyword", "0:8:1 variable+declaration", "0:10:1 number", "1:1:3 function", "1:5:1 variable"],
            Tokens("(define x 1)\n(foo x)"));

    [Fact]
    public void ARecordIsAType()
    {
        var tokens = Tokens("(defrecord point (x y))\n(point 1 2)");
        Assert.Contains("0:11:5 type+declaration", tokens);
        Assert.Contains("1:1:5 type", tokens);
    }

    [Fact]
    public void ALocalHidesAGlobalOfTheSameName()
    {
        var tokens = Tokens("(define (f) 1)\n(define (g f) (f 2))");
        Assert.Contains("1:11:1 parameter+declaration", tokens);
        Assert.Contains("1:15:1 parameter", tokens);
    }

    [Fact]
    public void AnImportedFunctionIsAFunction()
    {
        using var ws = new TempWorkspace(("mod.lsp", "(module m (export shout limit))\n(define (shout s) s)\n(define limit 3)\n"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        var tokens = Tokens("(require m :refer (shout limit))\n(shout limit)", existing: client, uri: ws.UriOf("user.lsp"));
        Assert.Contains("1:1:5 function", tokens);
        Assert.Contains("1:7:5 variable", tokens);
    }

    [Fact]
    public void TextThatDoesNotParseStillGetsItsLexicalTokens()
    {
        var tokens = Tokens("; hi\n(f 1 \"a\"");
        Assert.Contains("0:0:4 comment", tokens);
        Assert.Contains("1:3:1 number", tokens);
        Assert.Contains("1:5:3 string", tokens);
    }

    [Fact]
    public void ARangeLimitsTheTokens()
    {
        var range = new JsonObject { ["start"] = TestClient.Position(1, 0), ["end"] = TestClient.Position(2, 0) };
        Assert.Equal(["1:0:1 number", "1:2:4 string"], Tokens("; one\n1 \"ab\"\n; three", "textDocument/semanticTokens/range", range));
    }
}
