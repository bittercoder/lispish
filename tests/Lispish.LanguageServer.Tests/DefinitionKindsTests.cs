using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>Arity checks and inlay hints for names defined more than once, and by forms other than define.</summary>
public class DefinitionKindsTests
{
    private const string Uri = "file:///a.lsp";

    private static List<string> Arity(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (string?)d!["code"] == "wrong-arity").Select(d => (string)d!["message"]!)];
    }

    private static List<string> Hints(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Request("textDocument/inlayHint", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject { ["start"] = TestClient.Position(0, 0), ["end"] = TestClient.Position(1000, 0) }
        })["result"]!.AsArray().Select(h => (string)h!["label"]!)];
    }

    // ---- a name defined more than once: the evaluator keeps the last, and a call may run before or after each

    [Fact]
    public void ARedefinedFunctionAcceptsTheArityOfAnyOfItsDefinitions()
    {
        const string defs = "(define (f a) a)\n(define (f a b) a)\n";
        Assert.Empty(Arity(defs + "(f 1)\n(f 1 2)"));
        Assert.Equal("'f' takes 1 or 2 arguments but is given 3", Assert.Single(Arity(defs + "(f 1 2 3)")));
    }

    [Fact]
    public void ARedefinedFunctionHintsFromTheDefinitionThatTakesThatManyArguments()
    {
        const string defs = "(define (f a) a)\n(define (f x y) x)\n";
        Assert.Equal(["a:"], Hints(defs + "(f 1)"));
        Assert.Equal(["x:", "y:"], Hints(defs + "(f 1 2)"));
        Assert.Empty(Hints(defs + "(f 1 2 3)"));
    }

    // ---- generic functions: a fixed number of parameters, which every method repeats

    [Fact]
    public void AGenericFunctionTakesExactlyItsDeclaredParameters()
    {
        const string defs = "(defgeneric area (shape scale))\n(defmethod area ((s int) k) s)\n";
        Assert.Empty(Arity(defs + "(area 1 2)"));
        Assert.Equal("'area' takes 2 arguments but is given 1", Assert.Single(Arity(defs + "(area 1)")));
        Assert.Equal(["shape:", "scale:"], Hints(defs + "(area 1 2)"));
    }

    // ---- records: a constructor, a predicate and an accessor for each field

    [Fact]
    public void ARecordConstructorTakesOneArgumentForEachField()
    {
        const string defs = "(defrecord Point (x y))\n";
        Assert.Empty(Arity(defs + "(Point 1 2)"));
        Assert.Equal("'Point' takes 2 arguments but is given 3", Assert.Single(Arity(defs + "(Point 1 2 3)")));
        Assert.Equal(["x:", "y:"], Hints(defs + "(Point 1 2)"));
    }

    [Fact]
    public void ARecordPredicateAndAccessorsTakeOneArgument()
    {
        const string defs = "(defrecord pt (x y))\n(define p (pt 1 2))\n";
        Assert.Empty(Arity(defs + "(pt? p)\n(pt-x p)"));
        Assert.Equal("'pt-x' takes 1 argument but is given 2", Assert.Single(Arity(defs + "(pt-x p p)")));
        Assert.Equal("'pt?' takes 1 argument but is given 0", Assert.Single(Arity(defs + "(pt?)")));
    }

    // ---- macros: the call is not evaluated as written, but its arguments are matched against the parameters

    [Fact]
    public void AMacroCallIsCheckedAgainstTheMacrosParameters()
    {
        const string defs = "(defmacro twice (form) (list 'do form form))\n(defmacro all (first & more) first)\n";
        Assert.Empty(Arity(defs + "(twice (print 1))\n(all 1)\n(all 1 2 3)"));
        Assert.Equal("'twice' takes 1 argument but is given 2", Assert.Single(Arity(defs + "(twice 1 2)")));
        Assert.Equal("'all' takes at least 1 arguments but is given 0", Assert.Single(Arity(defs + "(all)")));
    }

    [Fact]
    public void AMacroCallHintsItsParametersAndItsArgumentsAreStillNotChecked()
    {
        const string defs = "(defmacro twice (form) (list 'do form form))\n(define (f a) a)\n";
        Assert.Equal(["form:"], Hints(defs + "(twice (f 1 2))"));
        Assert.Empty(Arity(defs + "(twice (f 1 2))"));
    }
}
