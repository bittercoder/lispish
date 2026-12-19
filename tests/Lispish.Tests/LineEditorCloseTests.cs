using Lispish;

namespace Lispish.Tests;

public class LineEditorCloseTests
{
    private static ConsoleKeyInfo Key(char c) => new(c, default, false, false, false);
    private static ConsoleKeyInfo Enter => new('\r', ConsoleKey.Enter, false, false, false);
    private static ConsoleKeyInfo Left => new('\0', ConsoleKey.LeftArrow, false, false, false);

    // A terminal sends Ctrl+] as the control character 0x1D, with or without saying which key it was.
    private static ConsoleKeyInfo CtrlBracket => new('\u001d', ConsoleKey.Oem6, false, false, true);
    private static ConsoleKeyInfo CtrlBracketNoChar => new('\0', ConsoleKey.Oem6, false, false, true);

    private static string? Read(string before, params ConsoleKeyInfo[] keys)
    {
        var queue = new Queue<ConsoleKeyInfo>(keys);
        return new LineEditor(queue.Dequeue, new StringWriter(), () => 80, color: false).ReadLine("> ", before);
    }

    [Fact]
    public void CtrlBracket_AddsTheBracketsThatAreMissing() =>
        Assert.Equal("(define (f x) (+ x 1))",
            Read("", [.. "(define (f x) (+ x 1".Select(Key), CtrlBracket, Enter]));

    [Fact]
    public void CtrlBracket_WorksWhenTheTerminalSaysOnlyWhichKey() =>
        Assert.Equal("(a (b))", Read("", [.. "(a (b".Select(Key), CtrlBracketNoChar, Enter]));

    [Fact]
    public void CtrlBracket_ClosesWhatEarlierLinesLeftOpen() =>
        Assert.Equal("))", Read("(define (f x)\n  (+ x 1\n", CtrlBracket, Enter));

    [Fact]
    public void CtrlBracket_ClosesAtTheCursor_AndLeavesWhatIsAfterIt()
    {
        // (a (b |) c) with the cursor after b: the text after the cursor closes them already.
        Assert.Equal("(a (b) c)", Read("", [.. "(a (b) c)".Select(Key), .. Enumerable.Repeat(Left, 4), CtrlBracket, Enter]));
        // (a (b |\n: only the form at the cursor is closed, and the cursor ends up after what was typed.
        Assert.Equal("(a (b))", Read("", [.. "(a (b".Select(Key), CtrlBracket, CtrlBracket, Enter]));
    }

    [Fact]
    public void CtrlBracket_DoesNothingInAString() =>
        Assert.Equal("(a \"te", Read("", [.. "(a \"te".Select(Key), CtrlBracket, Enter]));
}
