using Lispish;

namespace Lispish.Tests;

public class LineEditorMultilineTests
{
    private static ConsoleKeyInfo Key(char c) => new(c, default, false, false, false);
    private static ConsoleKeyInfo Enter => new('\r', ConsoleKey.Enter, false, false, false);
    private static ConsoleKeyInfo AltEnter => new('\r', ConsoleKey.Enter, false, true, false);
    private static ConsoleKeyInfo Left => new('\0', ConsoleKey.LeftArrow, false, false, false);
    private static ConsoleKeyInfo Up => new('\0', ConsoleKey.UpArrow, false, false, false);
    private static ConsoleKeyInfo Down => new('\0', ConsoleKey.DownArrow, false, false, false);
    private static ConsoleKeyInfo Home => new('\0', ConsoleKey.Home, false, false, false);
    private static ConsoleKeyInfo End => new('\0', ConsoleKey.End, false, false, false);
    private static ConsoleKeyInfo Backspace => new('\b', ConsoleKey.Backspace, false, false, false);
    private static ConsoleKeyInfo[] Type(string text) => [.. text.Select(Key)];

    private static string? Read(bool parinfer, params ConsoleKeyInfo[] keys)
    {
        var queue = new Queue<ConsoleKeyInfo>(keys);
        return new LineEditor(queue.Dequeue, new StringWriter(), () => 80, color: false, parinfer: parinfer,
            incomplete: Repl.IsIncomplete).ReadLine("> ");
    }

    [Fact]
    public void Enter_OnInputThatIsNotFinished_StartsANewLineInTheSameInput() =>
        Assert.Equal("(+ 1\n2)", Read(false, [.. Type("(+ 1"), Enter, .. Type("2)"), Enter]));

    [Fact]
    public void Up_MovesToTheLineBefore_WhereTypingEditsIt() =>
        Assert.Equal("(+ 1 9\n2)", Read(false, [.. Type("(+ 1"), Enter, .. Type("2)"), Up, End, .. Type(" 9"), Down, Enter]));

    [Fact]
    public void Home_GoesToTheStartOfTheLine_NotOfTheInput() =>
        Assert.Equal("(+ 1\n  2)", Read(false, [.. Type("(+ 1"), Enter, .. Type("2)"), Home, .. Type("  "), Enter]));

    [Fact]
    public void BackspaceAtTheStartOfALine_JoinsItToTheOneBefore() =>
        Assert.Equal("(+ 12)", Read(false, [.. Type("(+ 1"), Enter, .. Type("2)"), Home, Backspace, Enter]));

    [Fact]
    public void WithParinfer_EnterAtTheEndTakesTheInput() =>
        Assert.Equal("(+ 1 2)", Read(true, [.. Type("(+ 1 2"), Enter]));

    [Fact]
    public void WithParinfer_AltEnterStartsAnIndentedLine_AndTheBracketsFollowIt() =>
        Assert.Equal("(define (f x)\n  (* x 2))", Read(true, [.. Type("(define (f x)"), AltEnter, .. Type("(* x 2"), Enter]));

    [Fact]
    public void WithParinfer_EnterInTheMiddleOfCodeStartsAnIndentedLine() =>
        Assert.Equal("(a b\n   c)", Read(true, [.. Type("(a b c"), Left, Left, Enter, End, Enter]));

    [Fact]
    public void WithoutAnIncompleteCheck_EnterAlwaysTakesTheLine()
    {
        var queue = new Queue<ConsoleKeyInfo>([.. Type("(+ 1"), Enter]);
        Assert.Equal("(+ 1", new LineEditor(queue.Dequeue, new StringWriter(), () => 80, color: false).ReadLine("> "));
    }
}
