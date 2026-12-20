using Lispish;

namespace Lispish.Tests;

public class LineEditorCompletionTests
{
    private static ConsoleKeyInfo Key(char c) => new(c, default, false, false, false);
    private static ConsoleKeyInfo Key(ConsoleKey key) => new('\0', key, false, false, false);
    private static ConsoleKeyInfo Tab => new('\t', ConsoleKey.Tab, false, false, false);
    private static ConsoleKeyInfo Esc => new('\u001b', ConsoleKey.Escape, false, false, false);
    private static ConsoleKeyInfo Up => Key(ConsoleKey.UpArrow);
    private static ConsoleKeyInfo Down => Key(ConsoleKey.DownArrow);
    private static ConsoleKeyInfo Enter => new('\r', ConsoleKey.Enter, false, false, false);

    private static ConsoleKeyInfo[] Typed(string text) => [.. text.Select(Key)];

    // Completes the word before the cursor from a fixed list.
    private static Completions Complete(string text, int cursor, params string[] words)
    {
        var start = text.LastIndexOf(' ', Math.Max(cursor - 1, 0), cursor) + 1;
        var typed = text[start..cursor];
        string[] items = [.. words.Where(w => typed.Length > 0 && w != typed && w.StartsWith(typed))];
        return items.Length == 0 ? Completions.None : new(start, items);
    }

    private static (List<string?> Lines, List<string> Frames) Read(string[] words, int width, params ConsoleKeyInfo[][] keys)
    {
        var queue = new Queue<ConsoleKeyInfo>(keys.SelectMany(k => k));
        var output = new StringWriter();
        var frames = new List<string>(); // what had been written when each key was asked for, since the last one
        var written = 0;
        var editor = new LineEditor(() =>
        {
            frames.Add(output.ToString()[written..]);
            written = output.ToString().Length;
            return queue.Dequeue();
        }, output, () => width, color: false, (text, cursor) => Complete(text, cursor, words));
        var lines = new List<string?>();
        while (queue.Count > 0) lines.Add(editor.ReadLine("> "));
        frames.Add(output.ToString()[written..]);
        return (lines, frames);
    }

    [Fact]
    public void CtrlSpace_ListsEverythingBeforeAnythingIsTyped()
    {
        var output = new StringWriter();
        var ctrlSpace = new ConsoleKeyInfo('\0', ConsoleKey.Spacebar, false, false, true);
        var keys = new Queue<ConsoleKeyInfo>([ctrlSpace, Down, Enter, Enter]);
        var editor = new LineEditor(keys.Dequeue, output, () => 80, color: false,
            (text, cursor) => Completions.None,
            completeAll: (text, cursor) => new Completions(cursor, ["alpha", "beta"]));
        var line = editor.ReadLine("> ");
        Assert.Equal("beta", line); // Down chose the second, and Enter took it
        Assert.Contains("alpha", output.ToString());
    }

    [Fact]
    public void CtrlSpace_DoesNothingWithoutAWayToComplete()
    {
        var keys = new Queue<ConsoleKeyInfo>([new('\0', ConsoleKey.Spacebar, false, false, true), Enter]);
        var editor = new LineEditor(keys.Dequeue, new StringWriter(), () => 80, color: false);
        Assert.Equal("", editor.ReadLine("> "));
    }

    [Fact]
    public void WhatEachSuggestionIsIsShownBesideIt()
    {
        var output = new StringWriter();
        var keys = new Queue<ConsoleKeyInfo>([.. Typed("a"), Enter]);
        var editor = new LineEditor(keys.Dequeue, output, () => 80, color: false,
            (text, cursor) => new Completions(0, ["apple", "apricot"], ["a fruit", null]));
        editor.ReadLine("> ");
        Assert.Contains("> apple    a fruit", output.ToString());
        Assert.Contains("  apricot", output.ToString());
        Assert.DoesNotContain("apricot ", output.ToString()); // nothing is written after a name with no description
    }

    [Fact]
    public void ADescription_IsCutToTheWidth()
    {
        var output = new StringWriter();
        var keys = new Queue<ConsoleKeyInfo>([.. Typed("a"), Enter]);
        var editor = new LineEditor(keys.Dequeue, output, () => 14, color: false,
            (text, cursor) => new Completions(0, ["apple"], ["a very long description"]));
        editor.ReadLine("> ");
        Assert.Contains("> apple  a ve", output.ToString());
    }

    [Fact]
    public void WhatEachSuggestionIsIsMarkedBeforeItsName()
    {
        var output = new StringWriter();
        var keys = new Queue<ConsoleKeyInfo>([.. Typed("a"), Enter]);
        var editor = new LineEditor(keys.Dequeue, output, () => 80, color: false,
            (text, cursor) => new Completions(0, ["apple", "apricot"], null, ["function", null]));
        editor.ReadLine("> ");
        Assert.Contains("> ƒ apple", output.ToString());
        Assert.Contains("    apricot", output.ToString()); // not known: no mark, but the names stay in line
    }

    [Fact]
    public void WhatIsWrittenOfTheChosenSuggestionIsShownBelowTheList()
    {
        var output = new StringWriter();
        var keys = new Queue<ConsoleKeyInfo>([.. Typed("a"), Down, Enter, Enter]);
        var asked = new List<(string, string)>();
        var editor = new LineEditor(keys.Dequeue, output, () => 80, color: false,
            (text, cursor) => new Completions(0, ["apple", "apricot"]), null, null,
            (name, text) =>
            {
                asked.Add((name, text));
                return $"({name} x)\nfunction\n\nDoes {name}.";
            });
        editor.ReadLine("> ");
        var shown = output.ToString();
        Assert.Contains("  (apple x)", shown);
        Assert.Contains("  Does apricot.", shown); // after Down
        Assert.Equal([("apple", "a"), ("apricot", "a")], asked.Distinct());
    }

    [Fact]
    public void TheDocumentationIsCutToTheWidth_AndToAFewLines()
    {
        var output = new StringWriter();
        var keys = new Queue<ConsoleKeyInfo>([.. Typed("a"), Enter]);
        var editor = new LineEditor(keys.Dequeue, output, () => 12, color: false,
            (text, cursor) => new Completions(0, ["apple"]), null, null,
            (name, text) => string.Join("\n", Enumerable.Range(1, 20).Select(i => $"line {i} is long")));
        editor.ReadLine("> ");
        Assert.Contains("  line 1 is\r\n", output.ToString());
        Assert.DoesNotContain("line 1 is l", output.ToString()); // cut at the width less one
        Assert.DoesNotContain("line 9", output.ToString());
    }

    private static readonly string[] Words = ["apple", "apricot", "banana"];

    private static string? Line(params ConsoleKeyInfo[][] keys) => Read(Words, 80, keys).Lines.Single();

    [Fact]
    public void TabTakesTheFirstSuggestion() => Assert.Equal("apple", Line(Typed("ap"), [Tab, Enter]));

    [Fact]
    public void UpAndDownChooseASuggestionAndWrapAround()
    {
        Assert.Equal("apricot", Line(Typed("ap"), [Down, Tab, Enter]));
        Assert.Equal("apricot", Line(Typed("ap"), [Up, Tab, Enter]));
        Assert.Equal("apple", Line(Typed("ap"), [Down, Down, Tab, Enter]));
    }

    [Fact]
    public void TypingFiltersTheSuggestions() => Assert.Equal("apricot", Line(Typed("apr"), [Tab, Enter]));

    [Fact]
    public void BackspaceWidensThemAgain() => Assert.Equal(
        "apple", Line(Typed("apr"), [Key(ConsoleKey.Backspace), Tab, Enter]));

    [Fact]
    public void EnterSubmitsWhatWasTyped() => Assert.Equal("ap", Line(Typed("ap"), [Enter]));

    [Fact]
    public void EscapeClosesTheMenuSoUpRecallsAnEarlierLine() => Assert.Equal(
        ["banana", "banana"], Read(Words, 80, Typed("banana"), [Enter], Typed("ap"), [Esc, Up, Enter]).Lines);

    [Fact]
    public void TabReopensAClosedMenu() => Assert.Equal("apricot", Line(Typed("ap"), [Esc, Tab, Down, Tab, Enter]));

    [Fact]
    public void TabCompletesAtOnceWhenThereIsOneSuggestion() => Assert.Equal(
        "banana", Line(Typed("b"), [Esc, Tab, Enter]));

    [Fact]
    public void TabInsertsASpaceWhenThereIsNothingToSuggest() => Assert.Equal("x ", Line(Typed("x"), [Tab, Enter]));

    [Fact]
    public void TextAfterTheCursorIsKept() => Assert.Equal("apple!", Line(
        Typed("a!"), [Key(ConsoleKey.LeftArrow), Key('p'), Tab, Enter]));

    [Fact]
    public void TheCompleterSeesTheLinesBeingContinued()
    {
        var queue = new Queue<ConsoleKeyInfo>([Key('b'), Tab, Enter]);
        var seen = "";
        var editor = new LineEditor(queue.Dequeue, new StringWriter(), () => 80, color: false, (text, cursor) =>
        {
            seen = text[..cursor];
            return Complete(text.Replace('\n', ' '), cursor, Words);
        });

        Assert.Equal("banana", editor.ReadLine("> ", "(list"));
        Assert.StartsWith("(list\n", seen);
    }

    [Fact]
    public void RecallingALineDoesNotOpenTheMenu() => Assert.Equal(
        ["ap", "bx", "ap"],
        Read(Words, 80, Typed("ap"), [Enter], Typed("bx"), [Enter], [Up, Up, Enter]).Lines);

    [Fact]
    public void TheMenuIsShownBelowTheLineWithTheCursorLeftOnTheLine()
    {
        var shown = Read(Words, 80, Typed("ap"), [Enter]).Frames[2];
        Assert.Contains("> ap\r\n> apple\r\n  apricot", shown);
        Assert.EndsWith("\u001b[2A\r\u001b[4C", shown);
    }

    [Fact]
    public void TheMenuIsClearedWhenTheLineIsSubmitted() =>
        Assert.DoesNotContain("apple", Read(Words, 80, Typed("ap"), [Enter]).Frames[3]);

    [Fact]
    public void ALongMenuScrollsAndSuggestionsAreCutToFit()
    {
        string[] words = [.. Enumerable.Range(0, 20).Select(i => $"item{i:00}-with-a-long-name")];
        var frames = Read(words, 12, Typed("i"), [Up, Enter, Enter]).Frames;
        Assert.Equal(8, frames[1].Split("\r\n").Length - 1);
        Assert.Contains("  item01-wi", frames[1]);
        Assert.DoesNotContain("item00-with", frames[1]);
        Assert.Contains("> item19-wi", frames[2]);
        Assert.DoesNotContain("item11", frames[2]);
    }

    [Fact]
    public void EnterTakesASuggestionThatWasChosenAndASecondEnterSubmits() => Assert.Equal(
        "apricot", Line(Typed("ap"), [Down, Enter, Enter]));

    [Fact]
    public void EnterSubmitsAfterTypingOnFromAChoice() => Assert.Equal("apr", Line(Typed("ap"), [Down, Key('r'), Enter]));

    [Fact]
    public void ATabThatArrivesWithMoreInputIsASpace()
    {
        // As when pasting: the keys after the tab are already waiting.
        var queue = new Queue<ConsoleKeyInfo>([.. Typed("ap"), Tab, Key('1'), Enter]);
        var editor = new LineEditor(queue.Dequeue, new StringWriter(), () => 80, color: false,
            (text, cursor) => Complete(text, cursor, Words), keyWaiting: () => queue.Count > 0);
        Assert.Equal("ap 1", editor.ReadLine("> "));
    }

    // The editor of the terminal's REPL, with the completer it has there.
    [Theory]
    [InlineData("(?System.Environment.CurrentDirectory.Le", "(?System.Environment.CurrentDirectory.Length")]
    [InlineData("(System.Environment.CurrentDirectory?.Le", "(System.Environment.CurrentDirectory?.Length")]
    [InlineData("($ \"in {System.Environment.CurrentDirectory?.Le", "($ \"in {System.Environment.CurrentDirectory?.Length")]
    [InlineData("(System.Math.Ma", "(System.Math.Max")]
    public void TheReplCompletesAChainOfMembers(string typed, string expected)
    {
        var keys = new Queue<ConsoleKeyInfo>([.. Typed(typed), Tab, Enter, Enter]);
        using var own = new Evaluator();
        var completer = new Completer(own);
        var editor = new LineEditor(keys.Dequeue, new StringWriter(), () => 120, color: false,
            (text, cursor) => completer.Complete(text, cursor));
        Assert.StartsWith(expected, editor.ReadLine("> "));
    }
}

public class LineEditorSignatureTests
{
    private static ConsoleKeyInfo Key(char c) => new(c, default, false, false, false);
    private static ConsoleKeyInfo Enter => new('\r', ConsoleKey.Enter, false, false, false);

    private static SignatureLine? Fake(string text, int cursor) =>
        text[..cursor].EndsWith("(f ") ? new SignatureLine("(f a b)", [(3, 4), (5, 6)], 1)
        : text[..cursor].EndsWith("(h ") ? new SignatureLine("(h x)", [(3, 4)], 0, "options: :a; members: b c") : null;

    private static string Typed(string typed, bool color, int width = 80)
    {
        var output = new StringWriter();
        var keys = new Queue<ConsoleKeyInfo>([.. typed.Select(Key), Enter]);
        new LineEditor(keys.Dequeue, output, () => width, color, signature: Fake).ReadLine("> ");
        return output.ToString();
    }

    [Fact]
    public void TheSignatureIsShownBelowTheLineWhileTheCursorIsInACall()
    {
        var shown = Typed("(f ", color: false);
        Assert.Contains("  (f a ‹b›)", shown);
    }

    [Fact]
    public void WhatCanBeWrittenNextIsShownUnderTheSignature()
    {
        var shown = Typed("(h ", color: false);
        Assert.Contains("  (h ‹x›)\r\n  options: :a; members: b c", shown);
    }

    [Fact]
    public void TheSignatureIsNotShownOutsideACall() => Assert.DoesNotContain("(f a b)", Typed("(g ", color: false));

    [Fact]
    public void TheParameterBeingWrittenIsInReverseWhereThereIsColour() =>
        Assert.Contains("(f a \u001b[7mb\u001b[0m)", Typed("(f ", color: true));
}
