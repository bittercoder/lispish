using Lispish;

namespace Lispish.Tests;

// Completing the parts of a.B.C, which stand for members one after another: the type of each decides what follows.
public class CompleterChainTests
{
    // The cursor is where the | is, or at the end.
    private static Completions Found(string source, string setup = "")
    {
        using var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(setup)) evaluator.Eval(expression);
        var cursor = source.IndexOf('|');
        if (cursor < 0) cursor = source.Length;
        else source = source.Remove(cursor, 1);
        return new Completer(evaluator).Complete(source, cursor);
    }

    private static (string Replaced, IReadOnlyList<string> Items) Complete(string source, string setup = "")
    {
        var found = Found(source, setup);
        var cursor = source.Contains('|') ? source.IndexOf('|') : source.Length;
        var text = source.Remove(source.Contains('|') ? cursor : source.Length, source.Contains('|') ? 1 : 0);
        return (found.Items.Count == 0 ? "" : text[found.Start..cursor], found.Items);
    }

    [Theory]
    [InlineData("(System.Math.Ma", "Max", "Ma")]
    [InlineData("(System.Math.", "PI", "")]
    [InlineData("(System.Environment.CurrentDirectory.Le", "Length", "Le")]
    [InlineData("(System.Environment.CurrentDirectory.Length.To", "ToString", "To")]
    [InlineData("(System.Environment.CurrentDirectory.Split.Le", "Length", "Le")] // a method gives what it returns
    [InlineData("(System.IO.Directory.GetCurrentDirectory.Tri", "Trim", "Tri")]
    [InlineData("(System.Text.Encoding.UTF8.GetBy", "GetBytes", "GetBy")]
    [InlineData("(System.Environment.CurrentDirectory.ToUpper.Le", "Length", "Le")]
    [InlineData("(System.Collections.Generic.EqualityComparer<System.String>.Default.Eq", "Equals", "Eq")]
    [InlineData("(System.Environment.SpecialFolder.Desk", "Desktop", "Desk")]
    [InlineData("(System.Environment.Spec", "SpecialFolder", "Spec")] // a nested type
    public void AChainOfDotsIsCompletedByTheTypeBeforeIt(string source, string item, string replaced)
    {
        var (written, items) = Complete(source);
        Assert.Contains(item, items);
        Assert.Equal(replaced, written);
    }

    [Theory]
    [InlineData("(?System.Environment.CurrentDirectory.Le")]
    [InlineData("(System.Environment.CurrentDirectory?.Le")]
    [InlineData("(?System.Environment.CurrentDirectory?.Le")]
    [InlineData("?System.Environment.CurrentDirectory.Le")]
    public void ANilSafeChainIsCompletedAsAnyOther(string source)
    {
        var (written, items) = Complete(source);
        Assert.Contains("Length", items);
        Assert.Equal("Le", written);
    }

    [Fact]
    public void ATypedDefIsCompletedByTheTypeOfItsValue() =>
        Assert.Contains("Length", Complete("(def (s :type Object) \"abc\")\n(s.Le").Items);

    [Theory]
    [InlineData("(s.Le")]
    [InlineData("(s?.Le")]
    [InlineData("(?s.Le")]
    [InlineData("(list s.Le")]
    public void AVariableIsTheRootOfAChain(string source)
    {
        var (written, items) = Complete(source, "(def s \"abc\")");
        Assert.Contains("Length", items);
        Assert.Equal("Le", written);
    }

    [Fact]
    public void AChainFromAVariableGoesOnThroughWhatEachMemberGives() =>
        Assert.Contains("ToString", Complete("(?s.Length.To", "(def s \"abc\")").Items);

    [Fact]
    public void AnObjectTheSessionHasIsCompletedByItsType() =>
        Assert.Contains("Append", Complete("(b.Ap", "(def b (new System.Text.StringBuilder))").Items);

    [Theory]
    [InlineData("(let [s \"abc\"] (s.Le", "Length")]
    [InlineData("(let [b (new System.Text.StringBuilder)] (b?.Ap", "Append")]
    [InlineData("(let [d System.Environment.CurrentDirectory] (?d.Le", "Length")]
    [InlineData("(let [d System.Environment:CurrentDirectory] (d.Le", "Length")]
    [InlineData("(let [d (System.IO.Directory:GetCurrentDirectory)] (d.Le", "Length")]
    [InlineData("(let [n 1 s \"abc\"] (s.Length.To", "ToString")]
    [InlineData("(let [s \"abc\"] (let [t s.Length] (t.To", "ToString")]
    public void ALocalIsTypedByWhatItWasGiven(string source, string item) => Assert.Contains(item, Complete(source).Items);

    [Fact]
    public void ADefinedValueInTheTextIsTypedByWhatItWasGiven() =>
        Assert.Contains("Length", Complete("(def s \"abc\")\n(s.Le").Items);

    [Theory]
    [InlineData("(def s \"abc\") ($ \"length {s.Le", "Length", "Le")]
    [InlineData("(def s \"abc\") ($ \"length {s?.Le", "Length", "Le")]
    [InlineData("(def s \"abc\") ($ \"length {?s.Le", "Length", "Le")]
    [InlineData("(def s \"abc\") ($ \"{s} and {s.Length.To", "ToString", "To")]
    [InlineData("($ \"in {System.Environment.CurrentDirectory.Le", "Length", "Le")]
    [InlineData("($ \"in {?System.Environment.CurrentDirectory.Le", "Length", "Le")]
    [InlineData("($ \"in {System.Math.Ma", "Max", "Ma")]
    [InlineData("(let [s \"abc\"] ($ \"{s?.Le", "Length", "Le")]
    [InlineData("(def s \"abc\") ($ \"{(.Length s)} {s.Le", "Length", "Le")]
    [InlineData("($ \"{(System.Math:Ma", "Max", "Ma")]
    public void ATemplateIsCompletedInsideItsBraces(string source, string item, string replaced)
    {
        var (written, items) = Complete(source);
        Assert.Contains(item, items);
        Assert.Equal(replaced, written);
    }

    [Theory]
    [InlineData("(def s \"abc\") ($ \"{s} s.Le")] // outside the braces
    [InlineData("(def s \"abc\") ($ \"{{s.Le")] // an escaped brace
    [InlineData("(def s \"abc\") (str \"{s.Le")] // not a template
    [InlineData("(def s \"abc\") ($ \"{s.Length,Le")] // a width
    [InlineData("(def s \"abc\") ($ \"{s.Length:Le")] // a format
    public void WhatIsNotAnExpressionOfATemplateIsNotCompleted(string source) => Assert.Empty(Complete(source).Items);

    [Fact]
    public void ANameAfterAQuestionMarkIsCompletedAsAName()
    {
        var (written, items) = Complete("(?my-v", "(def my-value 1)");
        Assert.Contains("my-value", items);
        Assert.Equal("my-v", written);
    }

    [Fact]
    public void MembersAreOfTheTypeAndNotItsStatics()
    {
        var items = Complete("(s.").Items;
        Assert.DoesNotContain("Join", Complete("(s.", "(def s \"abc\")").Items); // static of String
        Assert.Contains("Substring", Complete("(s.", "(def s \"abc\")").Items);
        Assert.DoesNotContain(Complete("(s.", "(def s \"abc\")").Items, i => i.StartsWith("get_"));
        Assert.Empty(items);
    }

    [Fact]
    public void TheyAreDescribedByTheTypeTheyGive() =>
        Assert.Contains("Int32", Found("(s.Le", "(def s \"abc\")").Detail(Found("(s.Le", "(def s \"abc\")").Items.ToList().IndexOf("Length"))!);

    [Fact]
    public void TheyAreMembers() =>
        Assert.Equal("member", Found("(s.Le", "(def s \"abc\")").Kind(Found("(s.Le", "(def s \"abc\")").Items.ToList().IndexOf("Length")));

    [Theory]
    [InlineData("(No.Such.Le")]
    [InlineData("(System.Environment.NoSuchThing.Le")]
    [InlineData("(System.Environment.CurrentDirectory.NoSuchThing.Le")]
    [InlineData("(System?.Environment.Cur")]
    public void WhatCannotBeTypedHasNothingToOffer(string source) => Assert.Empty(Complete(source).Items);

    [Fact]
    public void NamespacesAreStillOfferedWhereNoTypeIsYet() =>
        Assert.Contains("Generic", Complete("(System.Collections.Gen").Items);

    [Theory]
    [InlineData("(?System.Math:Ma", "Max", "Ma")]
    [InlineData("(System.Environment:CurrentDirectory.Le", "Length", "Le")]
    [InlineData("(?System.Environment:CurrentDirectory?.Le", "Length", "Le")]
    [InlineData("($ \"{(System.Environment:CurrentDirectory.Length.To", "ToString", "To")]
    public void TheColonFormIsCompletedWithAQuestionMarkAndAChain(string source, string item, string replaced)
    {
        var (written, items) = Complete(source);
        Assert.Contains(item, items);
        Assert.Equal(replaced, written);
    }

    [Theory]
    [InlineData("(System.Math.Acos.")] // takes arguments, so gives nothing to go on from
    [InlineData("(System.Math.Max.To")]
    [InlineData("(let [s \"abc\"] (s.Substring.Le")]
    public void AMethodThatNeedsArgumentsHasNothingAfterItUntilItIsCalled(string source) => Assert.Empty(Complete(source).Items);

    [Theory]
    [InlineData("(System.IO.Directory.GetCurrentDirectory.Le", "Length")]
    [InlineData("(System.Guid.NewGuid.ToS", "ToString")]
    [InlineData("(let [s \"abc\"] (s.Trim.To", "ToUpper")]
    public void AMethodThatTakesNothingIsGoneOnFrom(string source, string item) => Assert.Contains(item, Complete(source).Items);

    [Fact]
    public void WhatLispSlashDefineGivesIsKnown() =>
        Assert.Contains("Length", Complete("(lisp/define s \"abc\")\n(s.Le").Items);
}
