using Lispish;

namespace Lispish.Tests;

public class InheritedMemberHelpTests
{
    private const string ByLength =
        "(defclass ByLength\n  (:implements System.Collections.Generic.IComparer<string>\n    ";

    private const string Shape = "(definterface IShape\n  (Area [this] double)\n  (Scale [this (by int)] IShape)\n  (property Name string get))\n";

    private static (string Text, int Cursor) At(string source)
    {
        var cursor = source.IndexOf('|');
        return (source.Remove(cursor, 1), cursor);
    }

    private static SignatureLine? Signature(string source)
    {
        using var evaluator = new Evaluator();
        var (text, cursor) = At(source);
        return new SignatureHelper(evaluator).At(text, cursor);
    }

    private static Completions Complete(string source)
    {
        using var evaluator = new Evaluator();
        var (text, cursor) = At(source);
        return new Completer(evaluator).Complete(text, cursor);
    }

    [Theory]
    [InlineData("(Compare |", 0)]
    [InlineData("(Compare [this a b] |", 1)]
    public void AMemberOfAnInterfaceShowsWhatItTakesAndReturns(string written, int active)
    {
        var line = Signature(ByLength + written)!;

        Assert.Equal("(Compare [this x y] body...)", line.Label);
        Assert.Equal(active, line.Active);
        Assert.Equal("x:String, y:String → Int32", line.Hint);
    }

    [Fact]
    public void AMemberOfAnInterfaceInTheTextIsShownBeforeItHasRun()
    {
        var line = Signature(Shape + "(defclass Square (:implements IShape (Scale |")!;

        Assert.Equal("(Scale [this by] body...)", line.Label);
        Assert.Equal("by:int → IShape", line.Hint);
    }

    [Fact]
    public void AMethodThatABaseClassLetsBeOverriddenIsShown()
    {
        var line = Signature("(reify (:extends System.Object (ToString |")!;

        Assert.Equal("(ToString [this] body...)", line.Label);
        Assert.Equal("→ String", line.Hint);
    }

    [Theory]
    [InlineData("(Comp|", "Compare")]
    [InlineData("(|", "Compare")]
    public void TheMembersOfAnInterfaceAreOffered(string written, string expected) =>
        Assert.Contains(expected, Complete(ByLength + written).Items);

    [Fact]
    public void APropertyIsOfferedAfterTheWordProperty() =>
        Assert.Equal(["Name"], Complete(Shape + "(defclass Square (:implements IShape (property N|").Items);

    [Fact]
    public void AMemberThatIsWrittenIsNotOfferedAgain()
    {
        var found = Complete(Shape + "(defclass Square (:implements IShape (Area [this] 1) (|");

        Assert.Contains("Scale", found.Items);
        Assert.DoesNotContain("Area", found.Items);
    }

    [Fact]
    public void WithNoBracketTypedAMemberIsOfferedWithOne() =>
        Assert.Contains("(Compare", Complete(ByLength + "|").Items);

    [Fact]
    public void TheClauseSaysWhatIsStillToBeWritten() =>
        Assert.Equal("still to write: Name, Scale",
            Signature(Shape + "(defclass Square (:implements IShape (Area [this] 1) |")!.Hint);

    [Fact]
    public void ATypeThatIsNotKnownLeavesNamesAsTheyAre() =>
        Assert.Contains("comp", Complete("(defclass A (:implements INothing (com|").Items);
}
