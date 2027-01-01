namespace Lispish.LanguageServer.Tests;

public class FunctionFromCallActionTests
{
    private static string? Written(string code, int line, int character) =>
        Refactorings.At(code, line, character).Titled("Write the function") is { } action
            ? Refactorings.Apply(code, action)
            : null;

    [Fact]
    public void TheFunctionIsWrittenAboveTheCallWithWhatIsKnownOfItsArguments() =>
        Assert.Equal(
            "(def n 1)\n\n(defn area [(n :type Integer) (a :type String)]\n  nil)\n\n; The size.\n(print (area n \"cm\"))",
            Written("(def n 1)\n\n; The size.\n(print (area n \"cm\"))", 3, 9));

    [Fact]
    public void KeywordArgumentsBecomeKeyParameters() =>
        Assert.StartsWith("(defn box [x &key (width :type Integer)]\n  nil)\n\n",
            Written("(defn f [x]\n  (box x :width 2))", 1, 4));

    [Fact]
    public void TwoArgumentsOfOneNameAreToldApart() =>
        Assert.StartsWith("(defn add [x x2]\n", Written("(defn f [x]\n  (add x x))", 1, 4));

    [Fact]
    public void AKeyKeepsItsNameAndOnlyTrailingPairsAreKeys()
    {
        Assert.StartsWith("(defn box [width2 &key width]\n", Written("(defn f [width]\n  (box width :width width))", 1, 4)
            ?.Replace("(width :type Integer)", "width"));
        Assert.StartsWith("(defn g [(a :type Keyword) (b :type Integer) y]\n", Written("(defn f [y]\n  (g :x 1 y))", 1, 4));
    }

    [Fact]
    public void AThreadedStepIsNotWritten() => Assert.Null(Written("(defn f [x]\n  (-> x (frob 1)))", 1, 10));

    [Theory]
    [InlineData("(print missing)", 8)]        // not called
    [InlineData("(print 1)", 2)]              // defined
    public void NothingIsOffered(string code, int character) => Assert.Null(Written(code, 0, character));
}
