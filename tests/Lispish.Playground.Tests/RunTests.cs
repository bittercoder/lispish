namespace Lispish.Playground.Tests;

public class RunTests
{
    private static PlaygroundOutput Value(string text) => new(OutputKind.Value, text);
    private static PlaygroundOutput Printed(string text) => new(OutputKind.Printed, text);
    private static PlaygroundOutput Error(string text) => new(OutputKind.Error, text);

    private static async Task<List<PlaygroundOutput>> Run(string source)
    {
        var output = new List<PlaygroundOutput>();
        await PlaygroundSession.RunOnceAsync(source, output.Add);
        return output;
    }

    private static async Task<List<PlaygroundOutput>> RunLimited(string source, long steps)
    {
        var output = new List<PlaygroundOutput>();
        await PlaygroundSession.RunOnceAsync(source, output.Add, steps);
        return output;
    }

    [Fact]
    public async Task ACodeThatNeverEnds_IsStoppedAtTheLimitOfSteps_AndSaysSo()
    {
        var output = await RunLimited("(defn spin [n] (spin (+ n 1))) (println \"before\") (spin 0) (println \"not reached\")", 100_000);

        Assert.Equal("before\n", PrintedBy(output));
        var error = Assert.Single(output, o => o.Kind == OutputKind.Error);
        Assert.Contains("100000 steps", error.Text);
        Assert.Contains("Ctrl+Enter", error.Text);
    }

    [Fact]
    public async Task AProcessThatCrashes_IsReportedAsAnErrorWithItsColours()
    {
        var output = await Run("(def p (spawn (fn-async [] (throw (new System.InvalidOperationException \"oops\"))))) (await (wait-exit p))");

        var error = Assert.Single(output, o => o.Kind == OutputKind.Error);
        Assert.StartsWith("Process #<pid", error.Text);
        Assert.Contains("crashed:\n", error.Text);
        Assert.NotEmpty(error.Spans);
        Assert.DoesNotContain(output, o => o.Kind == OutputKind.Printed && o.Text.Contains("crashed"));
    }

    [Fact]
    public async Task ACodeThatEndsWithinTheLimit_IsRunToTheEnd() =>
        Assert.Equal([Value("3")], await RunLimited("(+ 1 2)", 100_000));

    [Fact]
    public async Task ACodeThatTakesManyStepsWithNoLimit_IsRunToTheEnd() =>
        Assert.Equal([Value("200000")], (await Run("(defn count [n] (if (< n 200000) (count (+ n 1)) n)) (count 0)")).Skip(1).ToList());

    [Fact]
    public async Task ACodeThatNeverEnds_CannotCatchTheStop()
    {
        var output = await RunLimited("(defn spin [n] (spin (+ n 1))) (try (spin 0) (catch System.Exception e (println \"caught\")))", 50_000);

        Assert.DoesNotContain("caught", PrintedBy(output));
        Assert.Single(output, o => o.Kind == OutputKind.Error);
    }

    // A number is written in two pieces, itself and the end of the line, so they are put together.
    private static string PrintedBy(List<PlaygroundOutput> output) =>
        string.Concat(output.Where(o => o.Kind == OutputKind.Printed).Select(o => o.Text));
    [Fact]
    public async Task AnErrorSaysHowItsPartsAreColoured()
    {
        var error = Assert.Single(await Run("(nope)"));

        Assert.Contains(error.Spans, s => s.Class == "label" && error.Text.Substring(s.Start, s.Length) == "error");
    }


    [Fact]
    public void Format_LaysCodeOutToTheWidth() =>
        Assert.Equal("(when a\n  b)", PlaygroundSession.Format("(when a b)", 6));

    [Theory]
    [InlineData("(defn f [x] (+ x 1", "))")]
    [InlineData("(a (b c", "))")]
    [InlineData("(a {:k (b", ")})")]
    [InlineData("(a #{1 2", "})")]
    [InlineData("(a) ; (", "")]
    [InlineData("(a)", "")]
    [InlineData("", "")]
    public void Closers_AreTheBracketsThatAreMissing(string source, string expected)
    {
        var closers = PlaygroundSession.Closers(source, source.Length);
        Assert.Equal(expected, closers);
        Assert.NotNull(Parser.ParseAll(source + closers));
    }

    [Theory]
    [InlineData("(a \"text")]
    [InlineData("(a #| comment")]
    [InlineData("(a))")]
    public void Closers_AreNothingWhereBracketsAreNotWhatIsMissing(string source) =>
        Assert.Null(PlaygroundSession.Closers(source, source.Length));

    // The cursor is where the | is.
    [Theory]
    [InlineData("(defn f [x] (+ x 1|\n\n(g)", "))")]
    [InlineData("(a (b |) c)", "")]
    [InlineData("(a (b c|\n d)", ")")]
    [InlineData("(a|)\n(b (c", "")]
    [InlineData("(a (b|\n(c", "))")]
    public void Closers_AreAddedAtTheCursor_WhereTheTextAfterItDoesNotCloseThem(string marked, string expected)
    {
        var cursor = marked.IndexOf('|');
        Assert.Equal(expected, PlaygroundSession.Closers(marked.Remove(cursor, 1), cursor));
    }

    [Fact]
    public void Closers_AreNothingForACursorInAString() =>
        Assert.Null(PlaygroundSession.Closers("(a \"text\")", 6));

    [Fact]
    public void TheNewSyntaxIsFormattedAndFinished()
    {
        Assert.Equal("(let [x 1]\n  x)", PlaygroundSession.Format("(let [x 1]\n x)", 60));
        Assert.Equal("]})", PlaygroundSession.Closers("(f {:a [1", 9));
    }

    [Fact]
    public void Format_GivesNothingForCodeThatDoesNotParse() => Assert.Null(PlaygroundSession.Format("(a", 60));

    [Fact]
    public async Task EveryExpression_GivesItsValueAsTheReplPrintsIt() =>
        Assert.Equal([Value("3"), Value("\"a\""), Value("(1 2)")], await Run("(+ 1 2) \"a\" (list 1 2)"));

    [Fact]
    public async Task WhatIsPrinted_ComesBeforeTheValue() =>
        Assert.Equal([Printed("hi\n"), Value("nil")], await Run("(System.Console:WriteLine \"hi\")"));

    [Fact]
    public async Task StandardError_IsPrintedToo() =>
        Assert.Equal([Printed("oops\n"), Value("nil")], await Run("(.WriteLine System.Console:Error \"oops\")"));

    [Fact]
    public async Task AnError_IsShownAsTheTerminalShowsIt_AndStopsTheRest()
    {
        var output = await Run("1 nope 2");
        Assert.Equal(
            [
                Value("1"),
                Error("error: Unbound symbol\n  ┌─ input:1:3\n  │\n1 │ 1 nope 2\n  │   ^^^^ nothing is named nope") with
                {
                    Message = "Unbound symbol: nope (line 1, column 3)"
                }
            ],
            output.Select(shown => shown with { Spans = [] }));
    }

    [Fact]
    public async Task AParseError_IsShownAsTheTerminalShowsIt()
    {
        var shown = Assert.Single(await Run("(+ 1"));
        Assert.StartsWith("error: Parse error\n", shown.Text);
        Assert.Equal("Unterminated list, missing ')' (line 1, column 1)", shown.Message);
    }

    [Fact]
    public async Task EachRunOnItsOwn_SharesNoDefinitions()
    {
        await Run("(def x 1)");
        Assert.Equal(OutputKind.Error, Assert.Single(await Run("x")).Kind);
    }

    [Fact]
    public async Task ALongSequence_IsShownAPageAtATime()
    {
        var output = await Run("(defn from [n] (lazy-seq (cons n (from (+ n 1))))) (from 0)");
        Assert.Equal(Value("; 50 shown, more to come. Type (more) for the next page."), output[^1]);
    }

    [Fact]
    public async Task TopLevelAwait_IsWaitedForWithoutBlocking()
    {
        var output = await Run("(await (System.Threading.Tasks.Task:Delay 20)) (System.Console:WriteLine \"after\") 1");
        Assert.Equal([Value("nil"), Printed("after\n"), Value("nil"), Value("1")], output);
    }

    [Fact]
    public async Task WhatIsPrintedAfterARunHasEnded_StillArrives()
    {
        // The text arrives while Console.Out is locked, so the rest of the test must not run there.
        var printed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await PlaygroundSession.RunOnceAsync(
            """
            (defn-async later []
              (await (System.Threading.Tasks.Task:Delay 2000))
              (System.Console:WriteLine "late"))
            (def task (later))
            """,
            output => { if (output.Kind == OutputKind.Printed) printed.TrySetResult(output.Text); });

        Assert.False(printed.Task.IsCompleted); // the run did not wait for it
        Assert.Equal("late\n", await printed.Task.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SessionsRunningAtOnce_KeepTheirOutputApart()
    {
        const string source = "(await (System.Threading.Tasks.Task:Delay 20)) (System.Console:WriteLine {0})";
        var runs = await Task.WhenAll(Run(source.Replace("{0}", "1")), Run(source.Replace("{0}", "2")));
        Assert.Equal("1\n", PrintedBy(runs[0]));
        Assert.Equal("2\n", PrintedBy(runs[1]));
    }
}
