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
        Assert.Equal("The function f takes 1 or 2 arguments but is given 3", Assert.Single(Arity(defs + "(f 1 2 3)")));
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
        Assert.Equal("The function area takes 2 arguments but is given 1", Assert.Single(Arity(defs + "(area 1)")));
        Assert.Equal(["shape:", "scale:"], Hints(defs + "(area 1 2)"));
    }

    // ---- records: a constructor, a predicate and an accessor for each field

    [Fact]
    public void ARecordConstructorTakesOneArgumentForEachField()
    {
        const string defs = "(defrecord Point (x y))\n";
        Assert.Empty(Arity(defs + "(Point 1 2)"));
        Assert.Equal("The record Point takes 2 arguments but is given 3", Assert.Single(Arity(defs + "(Point 1 2 3)")));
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
        Assert.Equal("The macro twice takes 1 argument but is given 2", Assert.Single(Arity(defs + "(twice 1 2)")));
        Assert.Equal("The macro all takes at least 1 argument but is given 0", Assert.Single(Arity(defs + "(all)")));
    }

    [Fact]
    public void AMacroCallHintsItsParametersAndItsArgumentsAreStillNotChecked()
    {
        const string defs = "(defmacro twice (form) (list 'do form form))\n(define (f a) a)\n";
        Assert.Equal(["form:"], Hints(defs + "(twice (f 1 2))"));
        Assert.Empty(Arity(defs + "(twice (f 1 2))"));
    }

    // ---- classes: constructors and static members are checked; instance methods are called on objects of unknown type

    private const string Todo = "(defclass Todo\n  (property Id int)\n  (property Title string))\n";

    [Fact]
    public void ANewOfAClassWithoutConstructorsTakesNothingOrEveryStoredProperty()
    {
        Assert.Empty(Arity(Todo + "(new Todo)\n(new Todo 1 \"x\")"));
        Assert.Equal("'new Todo' takes 0 or 2 arguments but is given 1", Assert.Single(Arity(Todo + "(new Todo 1)")));
        Assert.Equal(["Id:", "Title:"], Hints(Todo + "(new Todo 1 \"x\")"));
    }

    [Fact]
    public void ANewOfAClassWithConstructorsTakesTheParametersOfOneOfThem()
    {
        const string defs = "(defclass Box\n  (constructor (this (w int)) 1)\n  (constructor (this (w int) (h int)) 2))\n";
        Assert.Empty(Arity(defs + "(new Box 1)\n(new Box 1 2)"));
        Assert.Equal("'new Box' takes 1 or 2 arguments but is given 0", Assert.Single(Arity(defs + "(new Box)")));
        Assert.Equal(["w:", "h:"], Hints(defs + "(new Box 1 2)"));
    }

    [Fact]
    public void AClassThatExtendsAnotherWithoutConstructorsIsNotChecked()
    {
        Assert.Empty(Arity("(defclass Derived\n  (:extends System.Exception)\n  (property Code int))\n(new Derived \"m\" 1)"));
    }

    [Fact]
    public void AStaticMemberCallIsCheckedAgainstTheStaticMembersOfThatName()
    {
        const string defs = "(defclass Calc\n  (static Add ((a int) (b int)) int (+ a b))\n  (static Add ((a int)) int a))\n";
        Assert.Empty(Arity(defs + "(Calc:Add 1)\n(Calc:Add 1 2)\n(Calc:Other 1 2 3)"));
        Assert.Equal("'Calc:Add' takes 2 or 1 arguments but is given 3", Assert.Single(Arity(defs + "(Calc:Add 1 2 3)")));
        Assert.Equal(["a:", "b:"], Hints(defs + "(Calc:Add 1 2)"));
    }

    [Fact]
    public void AStaticCallOnAClassThatExtendsAnotherIsNotChecked()
    {
        Assert.Empty(Arity("(defclass D\n  (:extends System.Object)\n  (static Add ((a int)) int a))\n(D:Add 1 2)"));
    }
}
