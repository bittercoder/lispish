using Lispish;

namespace Lispish.Tests;

public class LineEditorParinferTests
{
    private static ConsoleKeyInfo Key(char c) => new(c, default, false, false, false);
    private static ConsoleKeyInfo Enter => new('\r', ConsoleKey.Enter, false, false, false);
    private static ConsoleKeyInfo AltEnter => new('\r', ConsoleKey.Enter, false, true, false);
    private static ConsoleKeyInfo Left => new('\0', ConsoleKey.LeftArrow, false, false, false);
    private static ConsoleKeyInfo Backspace => new('\b', ConsoleKey.Backspace, false, false, false);

    private static string? Read(string before, bool parinfer, params ConsoleKeyInfo[] keys)
    {
        var queue = new Queue<ConsoleKeyInfo>(keys);
        return new LineEditor(queue.Dequeue, new StringWriter(), () => 80, color: false, parinfer: parinfer).ReadLine("> ", before);
    }

    private static ConsoleKeyInfo[] Type(string text) => [.. text.Select(Key)];

    [Fact]
    public void WithoutParinfer_NothingIsAdded() => Assert.Equal("(foo", Read("", false, [.. Type("(foo"), Enter]));

    [Fact]
    public void TheBracketsOfAFormAreAddedAsItIsTyped() =>
        Assert.Equal("(foo (bar 1))", Read("", true, [.. Type("(foo (bar 1"), Enter]));

    [Fact]
    public void TypingABracketOverOneThatWasAdded_LeavesItAsItIs() =>
        Assert.Equal("(foo (bar 1))", Read("", true, [.. Type("(foo (bar 1))"), Enter]));

    [Fact]
    public void TextTypedBeforeTheBrackets_GoesInsideThem() =>
        Assert.Equal("(foo bar baz)", Read("", true, [.. Type("(foo bar"), .. Type(" baz"), Enter]));

    [Fact]
    public void BackspaceOverABracketThatOpens_TakesItsBracketToo() =>
        Assert.Equal("foo", Read("", true, [.. Type("(foo"), Left, Left, Left, Backspace, Enter]));

    [Fact]
    public void AltEnter_LeavesTheBracketsOffSoThatTheFormContinues() =>
        Assert.Equal("(defn f [x", Read("", true, [.. Type("(defn f [x"), AltEnter]));

    [Fact]
    public void ALineThatContinuesAForm_StartsIndentedAndTheBracketsAreAddedForTheWholeForm() =>
        Assert.Equal("  (* x 2))", Read("(defn f [x]", true, [.. Type("(* x 2"), Enter]));

    [Fact]
    public void ALineThatContinuesAString_IsNotIndented() =>
        Assert.Equal("more", Read("(print \"a", true, [.. Type("more"), Enter]));

    [Theory]
    [InlineData("", "(+ x 1 ;", "(+ x 1) ;")]
    [InlineData("", "(g x ;; note", "(g x) ;; note")]
    [InlineData("", "(a (b ;c", "(a (b)) ;c")]
    [InlineData("(defn f [x]", "(* x 2 ; twice", "  (* x 2)) ; twice")]
    [InlineData("", "(+ (* x 2) ;", "(+ (* x 2)) ;")]
    [InlineData("(defn f [x]", "; note", "  ; note")]
    public void ACommentTypedWhereBracketsAreWaiting_GoesAfterThem(string before, string typed, string line) =>
        Assert.Equal(line, Read(before, true, [.. Type(typed), Enter]));

    [Theory]
    [InlineData("", "(+ x 1 #| note", "(+ x 1 #| note)")]
    [InlineData("", "(a (b #| c", "(a (b #| c))")]
    [InlineData("", "(+ x 1 #| note |# 2", "(+ x 1 #| note |# 2)")]
    [InlineData("", "(+ 1 #| ( |# 2", "(+ 1 #| ( |# 2)")]
    [InlineData("", "(+ 1 #| a #| b |# c", "(+ 1 #| a #| b |# c)")]
    [InlineData("(defn f [x]", "(* x 2 #| twice |#", "  (* x 2 #| twice |#))")]
    [InlineData("", "(a \"#|\" b", "(a \"#|\" b)")]
    public void ABlockCommentTypedWhereBracketsAreWaiting_AddsNoMore(string before, string typed, string line) =>
        Assert.Equal(line, Read(before, true, [.. Type(typed), Enter]));

    // The browser's editor asks Apply itself.
    [Fact]
    public void NothingIsInferredInsideABlockCommentThatIsNotEnded() =>
        Assert.False(Parinfer.Apply(Parinfer.Mode.Smart, "(+ x 1 #)", "(+ x 1 #|)", 9, 8).Success);

    [Fact]
    public void ACommentTypedAfterAnOpenerWasDeleted_GoesAfterTheBracketsThatAreLeft() =>
        Assert.Equal("(a) ;", Read("", true, [.. Type("(a ("), Backspace, .. Type(";"), Enter]));

    [Fact]
    public void ASemicolonInAString_LeavesTheBracketsAfterIt() =>
        Assert.Equal("(a \";\" b)", Read("", true, [.. Type("(a \";\" b"), Enter]));

}
