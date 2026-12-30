namespace Lispish.Tests;

// A definition that is broken or not finished takes no help away from the rest of the text.
public class HalfWrittenTests
{
    // The cursor is where the | is.
    private static (string Text, int Cursor) At(string textWithCursor)
    {
        var cursor = textWithCursor.IndexOf('|');
        return (textWithCursor.Remove(cursor, 1), cursor);
    }

    [Theory]
    [InlineData("(defn bad [a]\n  (foo a\n\n(defn good [x y] x)\n(good |)")]
    [InlineData("(defn bad [a]\n  (foo a\n\n(defn good [x y] x)\n(good |")]
    [InlineData("(defn bad [a]\n  \"never ended\n\n(defn good [x y] x)\n(good |")]
    [InlineData("(defn bad [a\n(defn good [x y] x)\n(good |")]
    public void AnUnfinishedDefinitionDoesNotHoldTheOnesAfterIt(string source)
    {
        var (text, cursor) = At(source);
        var evaluator = new Evaluator();
        Assert.Equal("(good x y)", new SignatureHelper(evaluator).At(text, cursor)?.Label);
        Assert.Equal("(good x y)", new Completer(evaluator).Help("good", text, cursor)?.Signature?.Replace("defn good [x y] x", "good x y"));
    }

    [Theory]
    [InlineData("(let [n 1]\n(foo n|)")]
    [InlineData("(let [n 1]\n(foo n|")]
    public void ACallThatIsNotIndentedIsStillInside(string source)
    {
        var (text, cursor) = At(source);
        Assert.Contains("n", new Completer(new Evaluator()).Complete(text, cursor, all: true).Items);
    }

    [Theory]
    [InlineData("(defn bad [x y] (x :))\n(bad|)")]
    [InlineData("(defn bad [x y]\n  (x y\n\n(bad|")]
    public void ABrokenDefinitionCanBeAskedAbout(string source)
    {
        var (text, cursor) = At(source);
        var help = new Completer(new Evaluator()).Help("bad", text, cursor);
        Assert.Equal("function", help?.Kind);
    }

    [Fact]
    public void ACallThatStartsLikeADefinitionStaysInside()
    {
        var (text, cursor) = At("(let [a 1]\n(default-value a|");
        Assert.Contains("a", new Completer(new Evaluator()).Complete(text, cursor, all: true).Items);
    }

    [Fact]
    public void AStringAtTheEndDoesNotCutUpTheFormsBefore()
    {
        const string text = "(do\n(def x 1))\n\"done\"";
        Assert.Contains("x", new Completer(new Evaluator()).Complete(text + "\n(x", text.Length + 3, all: true).Items);
        Assert.True(Syntax.Of(text).Top[0].Closed);
        Assert.Equal(2, Syntax.Of(text).Top.Count);
    }
}
