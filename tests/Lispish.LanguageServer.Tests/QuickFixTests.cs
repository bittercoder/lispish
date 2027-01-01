using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>The fixes that diagnostics propose, offered as quick fixes, and what the diagnostics say.</summary>
[LooseByDefault]
public class QuickFixTests
{
    private const string Uri = "file:///a.lsp";

    private static (JsonArray Diagnostics, JsonArray Actions) Open(string text, int line = 0, int character = 0,
        int endLine = 100)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        var published = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray();
        var actions = client.Request("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject
            {
                ["start"] = TestClient.Position(line, character),
                ["end"] = TestClient.Position(endLine, 0)
            },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() }
        })["result"]!.AsArray();
        return (published, new JsonArray([.. actions.Where(a => (string?)a!["kind"] == "quickfix").Select(a => a!.DeepClone())]));
    }

    private static string Apply(string text, JsonNode action)
    {
        var lines = text.Split('\n');
        int Offset(JsonNode p) => lines.Take((int)p["line"]!).Sum(l => l.Length + 1) + (int)p["character"]!;
        foreach (var edit in action["edit"]!["changes"]![Uri]!.AsArray().OrderByDescending(e => Offset(e!["range"]!["start"]!)))
            text = text[..Offset(edit!["range"]!["start"]!)] + (string)edit["newText"]! + text[Offset(edit["range"]!["end"]!)..];
        return text;
    }

    [Fact]
    public void AParseFixIsAnActionThatNamesItsDiagnostic()
    {
        const string text = "(def m {:a 1))";
        var (diagnostics, actions) = Open(text);
        var action = Assert.Single(actions)!;
        Assert.Equal("Replace ) with }", (string?)action["title"]);
        Assert.Equal("(def m {:a 1})", Apply(text, action));
        Assert.Equal((string?)diagnostics[0]!["message"], (string?)action["diagnostics"]![0]!["message"]);
        Assert.False((bool?)action["isPreferred"] ?? false); // only a likely one
    }

    [Theory]
    [InlineData("(defn f [&key width] width)\n(f :widht 2)", "(defn f [&key width] width)\n(f :width 2)")]
    [InlineData("(defn f [&key width] width)\n(f :width 1 :width (+ 1 1))", "(defn f [&key width] width)\n(f :width 1)")]
    [InlineData("(defn f [&key width] width)\n(f :width 1 ; note\n :width 2)", "(defn f [&key width] width)\n(f :width 1 ; note\n)")]
    public void AWrongKeywordHasAQuickFix(string text, string corrected) =>
        Assert.Equal(corrected, Apply(text, Assert.Single(Open(text).Actions)!));

    [Fact]
    public void OtherPlacesAreRelatedInformation()
    {
        var (diagnostics, _) = Open("(defn f [x]\n  (+ x 1)\n(def y 2)");
        var related = Assert.Single(diagnostics[0]!["relatedInformation"]!.AsArray())!;
        Assert.Equal("a ) is probably missing here", (string?)related["message"]);
        Assert.Equal(Uri, (string?)related["location"]!["uri"]);
        Assert.Equal(1, (int?)related["location"]!["range"]!["start"]!["line"]);
    }

    // The one warning of a code, the titles of its fixes, and the text with the first of them made.
    private static (string Message, string[] Titles, string Fixed) Warned(string text, string code)
    {
        var (diagnostics, actions) = Open(text);
        var diagnostic = Assert.Single(diagnostics, d => (string?)d!["code"] == code)!;
        var mine = actions.Where(a => (string?)a!["diagnostics"]?[0]?["code"] == code).ToList();
        return ((string)diagnostic["message"]!, [.. mine.Select(a => (string)a!["title"]!)],
            mine.Count > 0 ? Apply(text, mine[0]!) : text);
    }

    // As when it runs: tap is near map, but what was meant is how Lispish does what tap does elsewhere.
    [Fact]
    public void A_name_from_another_language_says_what_to_write_instead()
    {
        var (message, titles, _) = Warned("(print (tap 1))", "undefined-symbol");
        Assert.Contains("To see a value on its way through", message);
        Assert.DoesNotContain("Did you mean", message);
        Assert.Empty(titles);
    }

    [Theory]
    [InlineData("(def total 1)\n(print totl)", "undefined-symbol", "(def total 1)\n(print total)")]
    [InlineData("(defn f [count-of] (print count-fo))\n(f 1)", "undefined-symbol", "(defn f [count-of] (print count-of))\n(f 1)")]
    [InlineData("(print (new System.StringBuilder))", "unknown-type", "(print (new System.Text.StringBuilder))")]
    [InlineData("(print (System.Math:Abz -1))", "unknown-member", "(print (System.Math:Abs -1))")]
    [InlineData("(flow f\n  (numbers (flow/source (ch/range 3)))\n  (out (flow/sink print) :in numbrs))", "flow-unbound-input",
        "(flow f\n  (numbers (flow/source (ch/range 3)))\n  (out (flow/sink print) :in numbers))")]
    public void AWarningAboutANearNameOffersIt(string text, string code, string corrected)
    {
        var (message, titles, fixedText) = Warned(text, code);
        Assert.Single(titles);
        Assert.StartsWith("Did you mean ", titles[0]);
        Assert.Equal(corrected, fixedText);
    }

    [Fact]
    public void AnUndefinedNameSaysWhatWasProbablyMeant() =>
        Assert.Equal("'totl' is not defined\nDid you mean total?",
            Warned("(def total 1)\n(print totl)", "undefined-symbol").Message);

    [Fact]
    public void ANameThatABuiltInModuleExportsOffersTheRequire()
    {
        var (message, titles, fixedText) = Warned("(print (with-permit 1 2))", "undefined-symbol");
        Assert.Contains("(require lispish.stm :refer (with-permit))", titles[0]);
        Assert.StartsWith("(require lispish.stm :refer (with-permit))\n(print", fixedText);
    }

    private static string[] Messages(string text)
    {
        var (diagnostics, _) = Open(text);
        return [.. diagnostics.Where(d => (int?)d!["severity"] != 4).Select(d => (string)d!["message"]!)];
    }

    [Theory]
    [InlineData("(defun add [a b] (+ a b))", "(defn add [a b] (+ a b))")]
    [InlineData("(defun f (x) x)", "(defn f [x] x)")]
    public void AnotherLispsDefinitionIsOneWarningThatRewritesIt(string text, string corrected)
    {
        var (message, titles, fixedText) = Warned(text, "undefined-symbol");
        Assert.Contains("Write (defn ", message);
        Assert.Equal(corrected, fixedText);
        Assert.Single(Messages(text));
    }

    [Theory]
    [InlineData("(print (let ((x 1)) x))", "(print (let [x 1] x))")]
    [InlineData("(print (if true then 1 else 2))", "(print (if true 1 2))")]
    public void ABadShapeIsWarnedOfAsItFailsWhenRunAndIsFixed(string text, string corrected)
    {
        var (_, titles, fixedText) = Warned(text, "bad-form");
        Assert.Equal(corrected, fixedText);
        var (diagnostics, actions) = Open(text);
        Assert.Single(diagnostics);
        Assert.True((bool?)actions[0]!["isPreferred"]);
    }

    [Theory]
    [InlineData("(print (if 1 2 3 4))", "this is one more than if takes")]
    [InlineData("(print (fn x x))", "this is not a vector of parameters")]
    [InlineData("(print (cond ((= 1 1) 2)))", "this test has no result")]
    [InlineData("(defn f [a a] a)\n(f 1 2)", "Duplicate parameter: a")]
    [InlineData("(defn f [] (await 5))\n(f)", "this waits, and the function around it cannot")]
    [InlineData("(print (first 1 2))", "The function first takes 1 argument but is given 2")]
    [InlineData("(print (count))", "The function count takes 1 argument but is given 0")]
    [InlineData("(require lispish.frame :as f)", "require: there is no built-in module lispish.frame\nDid you mean lispish.frames?")]
    [InlineData("(require lispish.frames :as f)\n(print (f/colums 1))", "lispish.frames does not export colums\nDid you mean f/column or f/columns?")]
    [InlineData("(require lispish.testing :refer (deftset))", "lispish.testing does not export deftset\nDid you mean deftest?")]
    [InlineData("(flow f\n  (a))", "flow f: a node is written (id descriptor [:in ref...])")]
    [InlineData("(flow f a)", "flow f: a clause of a flow is a list, such as (id descriptor [:in ref...])")]
    [InlineData("(flow f\n  [a (flow/source (range 3))])", "flow f: a clause of a flow is a list, such as (id descriptor [:in ref...])")]
    [InlineData("(flow f\n  {:a 1})", "flow f: a clause of a flow is a list, such as (id descriptor [:in ref...])")]
    [InlineData("(flow f\n  \"doc\" \"more\")", "flow f: a clause of a flow is a list, such as (id descriptor [:in ref...])")]
    [InlineData("(defn-async f [] (receive))", "there is nothing to wait for")]
    [InlineData("(defn-async f [] (select))", "select has no operation here")]
    public void WhatFailsEveryTimeItRunsIsWarnedOf(string text, string message) =>
        // The message is the label, with the hint under it where there is one.
        Assert.StartsWith(message, Assert.Single(Messages(text)));

    [Theory]
    [InlineData("(defn-async f [] (await (delay-async 1)))\n(f)")]
    [InlineData("(defn f [] (fn-async [] (await (delay-async 1))))\n(f)")]
    [InlineData("(def x '(if 1 2 3 4))\n(print x (count (list 1)) (first (list 1)))")]
    [InlineData("(defmacro m [a] `(if ~a 1 2 3))\n(defn then [] 1)\n(print (if true (then) 2))")]
    public void CodeThatRunsIsNot(string text) => Assert.DoesNotContain(Messages(text), m => !m.Contains("never used"));

    [Fact]
    public void AMissingFileThatIsRequiredIsWarnedOf()
    {
        var folder = System.IO.Directory.CreateTempSubdirectory();
        try
        {
            using var client = new TestClient();
            client.Initialize();
            var uri = new Uri(System.IO.Path.Combine(folder.FullName, "a.lsp")).AbsoluteUri;
            client.Open(uri, "(require \"nothere.lsp\" :as n)");
            var diagnostic = Assert.Single(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray())!;
            Assert.Equal("require: there is no file nothere.lsp", (string?)diagnostic["message"]);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
