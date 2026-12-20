using Lispish;

namespace Lispish.Tests;

public class SignatureHelperTests
{
    private static SignatureLine? Help(string source, string setup = "")
    {
        using var evaluator = new Evaluator();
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
        Assert.Equal("options: :attributes :extends :implements; members: constructor event field method property static", hint);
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

    // .NET methods: the parameters of the overload that fits what has been written, as name:Type.
    [Fact]
    public void AMethodOfAChainShowsItsParameters()
    {
        var help = Help("(System.Math.PI.TryFormat ")!;
        Assert.StartsWith("(TryFormat destination:Span<Char> charsWritten:Int32& format:ReadOnlySpan<Char> provider:IFormatProvider", help.Label);
        Assert.Equal(0, help.Active);
        Assert.Equal("destination:Span<Char>", help.Label[help.Parameters[0].Start..help.Parameters[0].End]);
        Assert.Equal(1, Help("(System.Math.PI.TryFormat dest ")!.Active);
    }

    [Theory]
    [InlineData("(System.Math.Max ")]
    [InlineData("(System.Math:Max ")]
    public void AStaticMethodShowsItsParametersWhicheverWayItIsWritten(string source)
    {
        var help = Help(source)!;
        Assert.StartsWith("(Max ", help.Label);
        Assert.Contains("overloads", help.Hint);
        Assert.Equal(1, Help(source + "1 ")!.Active);
    }

    [Theory]
    [InlineData("(?System.Environment.CurrentDirectory.Replace \"a\" ", 1)]
    [InlineData("(System.Environment.CurrentDirectory?.Replace ", 0)]
    [InlineData("(let (s \"abc\") (s?.Substring 1 ", 1)]
    [InlineData("(let (s \"abc\") (?s.Substring ", 0)]
    public void ANilSafeChainShowsTheMethodAtItsEnd(string source, int active)
    {
        var help = Help(source)!;
        Assert.Equal(active, help.Active);
        Assert.DoesNotContain("this", help.Label);
    }

    [Fact]
    public void TheOverloadThatTakesWhatIsWrittenIsShown()
    {
        Assert.Equal("(Substring startIndex:Int32)", Help("(let (s \"abc\") (s.Substring ")!.Label);
        Assert.Equal("(Substring startIndex:Int32 length:Int32)", Help("(let (s \"abc\") (s.Substring 1 ")!.Label);
    }

    [Fact]
    public void AnInstanceMemberWrittenWithADotFirstSkipsTheObject()
    {
        Assert.Equal("(.Substring startIndex:Int32 length:Int32)", Help("(let (s \"abc\") (.Substring s 1 ")!.Label);
        Assert.Equal(1, Help("(let (s \"abc\") (.Substring s 1 ")!.Active);
    }

    [Fact]
    public void ACallInTheBracesOfATemplateIsHelpedToo() =>
        Assert.StartsWith("(Substring ", Help("(let (s \"abc\") ($ \"{(s.Substring ")!.Label);

    [Fact]
    public void WhatIsNotAMethodHasNoHelp()
    {
        Assert.Null(Help("(System.Math.PI "));
        Assert.Null(Help("(System.Math.NoSuch "));
        Assert.Null(Help("(No.Such.Thing "));
    }

    [Theory]
    [InlineData("(?System.Math:Max ")]
    [InlineData("(System.Environment:CurrentDirectory.Replace ")]
    [InlineData("(?System.Environment:CurrentDirectory?.Replace ")]
    public void AColonFormWithAQuestionMarkOrAChainShowsItsMethod(string source) =>
        Assert.NotNull(Help(source));

    [Fact]
    public void AMethodThatNeedsArgumentsIsNotChainedFromSoItsNextPartHasNoHelp() =>
        Assert.Null(Help("(System.Math.CopySign.TryFormat "));
}
