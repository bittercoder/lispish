using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ReferencesTests
{
    private const string Uri = "file:///a.lsp";

    /// <summary>
    /// Source for a test: ^ marks the cursor and § marks the start of each place that should be found. Both are
    /// taken out of the text.
    /// </summary>
    internal sealed class Marked
    {
        public string Text { get; }
        public int Line { get; }
        public int Character { get; }
        public List<string> Expected { get; } = [];

        public Marked(string marked)
        {
            var text = new System.Text.StringBuilder();
            var (line, character) = (0, 0);
            foreach (var c in marked)
            {
                if (c == '^') (Line, Character) = (line, character);
                else if (c == '§') Expected.Add($"{line}:{character}");
                else
                {
                    text.Append(c);
                    if (c == '\n') (line, character) = (line + 1, 0);
                    else character++;
                }
            }

            Text = text.ToString();
        }
    }

    internal static JsonObject Params(Marked at, bool? includeDeclaration = null)
    {
        var p = new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(at.Line, at.Character)
        };
        if (includeDeclaration is { } include) p["context"] = new JsonObject { ["includeDeclaration"] = include };
        return p;
    }

    private static string[] Places(JsonNode? locations) => locations!.AsArray()
        .Select(l => $"{(int)l!["range"]!["start"]!["line"]!}:{(int)l["range"]!["start"]!["character"]!}")
        .ToArray();

    private static void Found(string marked, bool dropsDeclaration = false)
    {
        var at = new Marked(marked);
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, at.Text);
        Assert.Equal(at.Expected, Places(client.Request("textDocument/references", Params(at, true))["result"]));
        if (!dropsDeclaration) return;
        Assert.Equal(at.Expected.Skip(1), Places(client.Request("textDocument/references", Params(at, false))["result"]));
    }

    [Fact]
    public void AdvertisesTheCapabilities()
    {
        using var client = new TestClient();
        var capabilities = client.Request("initialize", new JsonObject { ["processId"] = null, ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!;
        Assert.Equal(true, (bool?)capabilities["referencesProvider"]);
        Assert.Equal(true, (bool?)capabilities["documentHighlightProvider"]);
    }

    [Fact]
    public void FindsAParameterAndItsUses()
        => Found("(define (f §^x) (+ §x (* §x 2)))", dropsDeclaration: true);

    [Fact]
    public void AskingAtTheEndOfANameWorks()
        => Found("(define (f §x) (+ §x^ 1))");

    [Fact]
    public void AnInnerBindingShadowsAnOuterOne()
    {
        Found("(let (§x 1) (let (x 2) x) §^x)");
        Found("(let (x 1) (let (§x 2) §^x) x)");
    }

    [Fact]
    public void ALetValueSeesTheOuterNameNotItsOwn()
        => Found("(define §x 1)\n(let (x §x) x)\n§^x");

    [Fact]
    public void LaterLetBindingsSeeEarlierOnes()
        => Found("(let (§a 1 b §^a) b §a)");

    [Fact]
    public void AFunctionBoundByLetCanCallItself()
        => Found("(let (§^go (lambda (n) (§go (- n 1)))) (§go 3))");

    [Fact]
    public void AGlobalFunctionIsFoundAcrossTheDocument()
        => Found("(define (§^square x) (* x x))\n(§square 4)\n(map §square xs)", dropsDeclaration: true);

    [Fact]
    public void AMatchPatternBindsItsFieldsForItsResultOnly()
        => Found("(define §^r 10)\n(defunion shape (circle r))\n(match s (circle r) (* r r) :else §r)");

    [Fact]
    public void AMatchPatternsNamesAreLocalToTheirClause()
    {
        Found("(defunion shape (circle r) (rect w h))\n(match s (circle §^r) (* §r §r) (rect r h) (+ r h))");
        Found("(defunion shape (circle r) (rect w h))\n(match s (circle r) (* r r) (rect §^r h) (+ §r h))");
    }

    [Fact]
    public void ACaseIsFoundWhereItIsDefinedMatchedAndMade()
        => Found("(defunion shape (§^circle r) (rect w h))\n(match s (§circle r) r (rect w h) w)\n(§circle 1)");

    [Fact]
    public void AUnionOfTypesIsFoundWhereItIsDefinedAndUsed()
        => Found("(defunion §^IntOrText long string)\n(define u (new §IntOrText 1))");

    [Fact]
    public void ATypePatternBindsItsNameForItsResultOnly()
        => Found("(define §^n 10)\n(match v (long n) (+ n 1) :else §n)");

    [Fact]
    public void ALocalNameThatShadowsAGlobalIsNotThatGlobal()
        => Found("(define §^x 1)\n(define (f x) x)\n§x");

    [Fact]
    public void AGlobalAskedFromInsideAShadowingFunctionIsStillTheLocal()
        => Found("(define x 1)\n(define (f §x) §^x)\nx");

    [Fact]
    public void ParametersOfMacrosAreSeenInsideUnquotes()
        => Found("(defmacro twice (§^x) `(do ,§x ,§x))");

    [Fact]
    public void QuotedNamesAreNotReferences()
        => Found("(define (f §^x) (list 'x §x))");

    [Fact]
    public void ACatchNameIsLocalToItsBody()
        => Found("(try (f) (catch System.Exception §^e (g §e)))");

    [Fact]
    public void LoopsBindTheirNameInTheBody()
    {
        Found("(doseq (§^item items) (f §item))");
        Found("(dotimes (§^i 3) (f §i))");
    }

    [Fact]
    public void ADoseqCollectionDoesNotSeeTheItem()
        => Found("(define §items 1)\n(doseq (item §^items) (f item))");

    [Fact]
    public void AnIfLetNameIsOnlyInItsThenBranch()
    {
        Found("(if-let (§^v (f)) §v v2)");
        Found("(define §v 1)\n(if-let (v (f)) v §^v)");
        Found("(when-let (§^v (f)) (g §v) (h §v))");
    }

    [Fact]
    public void AnInnerDefineIsLocalAndCanBeUsedBeforeItIsWritten()
        => Found("(define (f) (§h) (define (§^h) 1) (§h))");

    [Fact]
    public void ALambdaAndTheArrowShorthandBindTheirParameters()
    {
        Found("(lambda (§^a b) (+ §a b))");
        Found("(=> §^a (f §a))");
        Found("(=> (§^a b) (f §a b))");
    }

    [Fact]
    public void ARestParameterIsBound()
        => Found("(define (f a & §^more) (g §more))");

    [Fact]
    public void ADefmethodsParametersAreLocalAndItsTypeIsAReference()
    {
        Found("(defmethod area ((§^s Square)) (side §s))");
        Found("(defrecord §^Square (side))\n(defmethod area ((s §Square)) 1)");
    }

    [Fact]
    public void AClassMethodsParametersAreLocal()
        => Found("(defclass Box\n  (method Grow (this (§^by int)) int\n    (+ §by 1)))");

    [Fact]
    public void ATypeNameLooksLikeAnyOtherName()
        => Found("(defclass §^Box\n  (method Make (this) §Box (new §Box)))");

    [Fact]
    public void AUsingNameIsBoundInItsBody()
        => Found("(using (§^s (open)) (read §s))");

    [Fact]
    public void NoReferencesWhereTheTextDoesNotParse()
    {
        var at = new Marked("(define (f ^x) (+ x");
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, at.Text);
        Assert.Empty(client.Request("textDocument/references", Params(at, true))["result"]!.AsArray());
    }

    [Fact]
    public void NoReferencesOffAName()
    {
        var at = new Marked("(f ^\"x\" 1)");
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, at.Text);
        Assert.Empty(client.Request("textDocument/references", Params(at, true))["result"]!.AsArray());
    }
}
