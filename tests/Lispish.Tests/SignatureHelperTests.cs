using Lispish;

namespace Lispish.Tests;

public class SignatureHelperTests
{
    private static SignatureLine? Help(string source, string setup = "")
    {
        var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(setup)) evaluator.Eval(expression);
        var cursor = source.IndexOf('|');
        if (cursor < 0) cursor = source.Length;
        else source = source.Remove(cursor, 1);
        return new SignatureHelper(evaluator).At(source, cursor);
    }

    [Fact]
    public void ABuiltInFunctionShowsItsParametersAndTheOneBeingWritten()
    {
        var help = Help("(map ")!;
        Assert.Equal("(map f coll & colls)", help.Label);
        Assert.Equal(0, help.Active);
        Assert.Equal(["f", "coll", "& colls"], help.Parameters.Select(p => help.Label[p.Start..p.End]));
        Assert.Equal(1, Help("(map inc ")!.Active);
        Assert.Equal(2, Help("(map inc xs ys zs ")!.Active); // the rest stays the one in use
        Assert.Equal(0, Help("(map|")?.Active ?? 0);
    }

    [Fact]
    public void TheCursorOnTheNameOrOutsideACallHasNoHelp()
    {
        Assert.Null(Help("(ma|p 1)"));
        Assert.Null(Help(""));
        Assert.Null(Help("(define x 1) "));
        Assert.Null(Help("(map \"a b |\")"));
        Assert.Null(Help("(map 1) ; (map |"));
    }

    [Fact]
    public void ASpecialFormShowsHowItIsWritten()
    {
        var help = Help("(if true ")!;
        Assert.Equal("(if test then [else])", help.Label);
        Assert.Equal(1, help.Active);
        Assert.Equal("(define (name parameter...) [doc] body...)", Help("(define (f a) ")!.Label);
        Assert.Equal("(define name expr)", Help("(define x ")!.Label);
    }

    [Fact]
    public void AFunctionTheSessionDefinedShowsItsParameters() =>
        Assert.Equal("(area r h)", Help("(area 1 ", "(define (area r h) (* r h))")!.Label);

    [Fact]
    public void AFunctionTheTextDefinesShowsItsParameters()
    {
        Assert.Equal("(sq x)", Help("(define (sq x) x)\n(sq ")!.Label);
        Assert.Equal("(twice f x)", Help("(defmacro twice (f x) x)\n(twice ")!.Label);
    }

    [Fact]
    public void AMemberFormShowsHowItIsWritten()
    {
        var help = Help("(defclass C (method Foo ")!;
        Assert.Equal("(method Name (this parameter...) ReturnType body...)", help.Label);
        Assert.Equal(1, help.Active);
    }

    [Fact]
    public void AnUnknownCallLeavesTheCallAroundIt() =>
        Assert.Equal("(map f coll & colls)", Help("(map (zzz 1 |")!.Label);

    [Fact]
    public void ANameBoundAroundTheCursorIsNotTheNameOfTheBuiltIn() => Assert.Null(Help("(define (f map) (map "));

    [Fact]
    public void AClassBodySaysWhatCanBeWrittenInIt()
    {
        var hint = Help("(defclass C ")!.Hint!;
        Assert.Equal("options: :attributes :extends :implements; members: constructor event method property static", hint);
        Assert.Equal("options: :attributes :extends; members: event property static", Help("(definterface I ")!.Hint);
        Assert.Contains("method", Help("(reify ")!.Hint!);
        Assert.Contains("property", hint);
        Assert.Contains("method", hint);
        Assert.Contains(":implements", hint);
        Assert.DoesNotContain("constructor", Help("(definterface I ")!.Hint!);
        Assert.Contains("method", Help("(defclass C (property P int)\n  ")!.Hint!);
        Assert.Null(Help("(if true ")!.Hint);
        Assert.Null(Help("(defclass ")?.Hint); // the name comes first
    }
}
