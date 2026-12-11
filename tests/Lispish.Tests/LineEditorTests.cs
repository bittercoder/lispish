using Lispish;

namespace Lispish.Tests;

public class LineEditorTests
{
    private static ConsoleKeyInfo Key(char c) => new(c, default, false, false, false);
    private static ConsoleKeyInfo Key(ConsoleKey key) => new('\0', key, false, false, false);
    private static ConsoleKeyInfo Ctrl(ConsoleKey key) => new((char)(key - ConsoleKey.A + 1), key, false, false, true);
    private static ConsoleKeyInfo Enter => new('\r', ConsoleKey.Enter, false, false, false);

    private static ConsoleKeyInfo[] Typed(string text) => [.. text.Select(Key)];

    // Reads one line for each Enter or Ctrl+D in the keys.
    private static (string?[] Lines, string Output) Read(string before, params ConsoleKeyInfo[][] keys)
    {
        var queue = new Queue<ConsoleKeyInfo>(keys.SelectMany(k => k));
        var output = new StringWriter();
        var editor = new LineEditor(queue.Dequeue, output, () => 80);
        var lines = new List<string?>();
        while (queue.Count > 0) lines.Add(editor.ReadLine("> ", before));
        return ([.. lines], output.ToString());
    }

    private static string? Line(params ConsoleKeyInfo[][] keys) => Read("", keys).Lines.Single();

    [Fact]
    public void ReadsWhatIsTyped() => Assert.Equal("(+ 1 2)", Line(Typed("(+ 1 2)"), [Enter]));

    [Fact]
    public void BackspaceAndDeleteRemoveCharacters() => Assert.Equal("cd", Line(
        Typed("abcd"), [Key(ConsoleKey.LeftArrow), Key(ConsoleKey.LeftArrow), Key(ConsoleKey.Backspace)],
        [Key(ConsoleKey.Home), Key(ConsoleKey.Delete), Enter]));

    [Fact]
    public void CanEditInTheMiddle() => Assert.Equal("(abc)", Line(
        Typed("(ac)"), [Key(ConsoleKey.LeftArrow), Key(ConsoleKey.LeftArrow), Key('b'), Enter]));

    [Fact]
    public void HomeEndAndTheirControlKeysMoveToEitherEnd() => Assert.Equal("(x)", Line(
        Typed("x"), [Key(ConsoleKey.Home), Key('('), Key(ConsoleKey.End), Key(')'), Ctrl(ConsoleKey.A), Ctrl(ConsoleKey.E), Enter]));

    [Fact]
    public void ControlUClearsTheLine() => Assert.Equal("b", Line(Typed("aaa"), [Ctrl(ConsoleKey.U), Key('b'), Enter]));

    [Fact]
    public void EmojiAreMovedOverAndDeletedWhole() => Assert.Equal("ab", Line(
        Typed("a😀b"), [Key(ConsoleKey.LeftArrow), Key(ConsoleKey.Backspace), Enter]));

    [Fact]
    public void UpAndDownGoThroughEarlierLines() => Assert.Equal(
        ["one", "two", "one", "new"],
        Read("", Typed("one"), [Enter], Typed("two"), [Enter],
            [Key(ConsoleKey.UpArrow), Key(ConsoleKey.UpArrow), Enter],
            Typed("new"), [Key(ConsoleKey.UpArrow), Key(ConsoleKey.DownArrow), Enter]).Lines);

    [Fact]
    public void ControlDOnAnEmptyLineEndsInput() => Assert.Null(Line([Ctrl(ConsoleKey.D)]));

    [Fact]
    public void ColoursWhileTyping() =>
        Assert.Contains("> \u001b[33m(\u001b[94mmap\u001b[0m", Read("", Typed("(map"), [Enter]).Output);

    [Fact]
    public void ColoursInTheLightOfEarlierLines() => // the line continues a string
        Assert.Contains("> \u001b[38;5;209ma\"\u001b[33m)", Read("(f \"x", Typed("a\")"), [Enter]).Output);
}
