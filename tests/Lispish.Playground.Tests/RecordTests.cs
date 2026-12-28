namespace Lispish.Playground.Tests;

// A whole run recorded, which the page's debugger steps back and forth through.
public class RecordTests
{
    private const string Factorial = """
        (defn factorial [n]
          (if (<= n 1)
              1
              (* n (factorial (- n 1)))))

        (def answer (factorial 5))
        (println "5! =" answer)
        """;

    private const string Fruit = """
        (flow fruit
          (words (flow/source (list "fig" "kiwi")))
          (shout (flow/map (fn [w] (.ToUpper w))) :in words)
          (long  (flow/filter (fn [w] (> (count w) 3))) :in shout)
          (show  (flow/sink println) :in long))

        (await (flow/wait (flow/start fruit)))
        """;

    private static Task<Recording> Record(string source, params string[] watches) =>
        PlaygroundSession.RecordAsync(source, watches);

    private static string Shown(IEnumerable<RecordedValue> values) =>
        string.Join(", ", values.Select(v => $"{v.Name}={v.Value}"));

    [Fact]
    public async Task EachLineReachedIsAStep()
    {
        var recording = await Record(Factorial);

        Assert.Equal(
            [1, 6, 2, 4, 2, 4, 2, 4, 2, 4, 2, 7],
            recording.Steps.Where(s => s.Kind == StepKind.Line).Select(s => s.Line));
        Assert.Equal(StepKind.End, recording.Steps[^1].Kind);
        Assert.Equal("5! = 120\n", string.Concat(recording.Output.Where(o => o.Kind == OutputKind.Printed).Select(o => o.Text)));
        Assert.Equal(recording.Output.Count, recording.Steps[^1].OutputCount);
        Assert.False(recording.Truncated);
    }

    [Fact]
    public async Task AStepHasTheCallsThatAreWaiting_AndWhatTheyWereGiven()
    {
        var recording = await Record(Factorial);

        var deepest = recording.Steps.Last(s => s.Kind == StepKind.Line && s.Line == 2);
        Assert.Equal(
            ["(factorial 1)", "(factorial 2)", "(factorial 3)", "(factorial 4)", "(factorial 5)", "<top-level>"],
            deepest.Stack);
        Assert.Equal("n=1", Shown(deepest.Variables));
    }

    [Fact]
    public async Task EachReturnIsAStepWithItsValue()
    {
        var recording = await Record(Factorial);

        Assert.Equal(
            ["(factorial 1)=1", "(factorial 2)=2", "(factorial 3)=6", "(factorial 4)=24", "(factorial 5)=120"],
            recording.Steps.Where(s => s.Kind == StepKind.Return).Select(s => $"{s.Returned!.Name}={s.Returned.Value}"));
    }

    [Fact]
    public async Task ARecursionIsUnfoldedIntoTheSumSoFar()
    {
        var recording = await Record(Factorial);
        var unfolded = recording.Steps.Where(s => s.Unfolded is not null).Select(s => s.Unfolded).ToList();

        Assert.Contains("(* 5 (* 4 (factorial 3)))", unfolded);
        Assert.Contains("(* 5 (* 4 (* 3 (* 2 (factorial 1)))))", unfolded);
        Assert.Contains("(* 5 (* 4 6))", unfolded);
        Assert.Equal("120", unfolded[^1]);
    }

    [Fact]
    public async Task ACallOfSomethingElseIsNotUnfolded()
    {
        var recording = await Record("(defn twice [x] (* 2 x))\n(defn f [x]\n  (+ 1 (twice x)))\n(f 3)");

        Assert.All(recording.Steps, step => Assert.Null(step.Unfolded));
    }

    [Fact]
    public async Task WhatTheProgramDefinesIsShownAtTheTopLevel()
    {
        var recording = await Record(Factorial);

        Assert.Equal("factorial=#<function factorial>, answer=120", Shown(recording.Steps[^1].Variables));
    }

    [Fact]
    public async Task AWatchIsEvaluatedInTheScopeOfEachStep()
    {
        var recording = await Record(Factorial, "(* n 10)", "(+ 1");
        var inside = recording.Steps.First(s => s.Kind == StepKind.Line && s.Line == 2);

        Assert.Equal("50", inside.Watches[0].Value);
        Assert.False(inside.Watches[0].Failed);
        Assert.True(inside.Watches[1].Failed);
        Assert.True(recording.Steps[0].Watches[0].Failed);
        Assert.Contains("n", recording.Steps[0].Watches[0].Value);
    }

    [Fact]
    public async Task EachItemThatEntersANodeOfAFlowIsAStep()
    {
        var recording = await Record(Fruit);
        var entered = recording.Steps.Where(s => s.Kind == StepKind.Node).Select(s => $"{s.Node} {s.Item}").ToList();

        Assert.Contains("shout \"fig\"", entered);
        Assert.Contains("long \"FIG\"", entered);
        Assert.Contains("show \"KIWI\"", entered);
        Assert.DoesNotContain("show \"FIG\"", entered);
        Assert.Equal(["words", "shout", "long", "show"], recording.Flow.Select(n => n.Id));
        Assert.Equal(["flow/source", "flow/map", "flow/filter", "flow/sink"], recording.Flow.Select(n => n.Kind));
        Assert.Equal(["long"], recording.Flow[3].Inputs);
    }

    [Fact]
    public async Task ARunThatFailsIsRecordedAsFarAsItGot()
    {
        var recording = await Record("(def a 1)\n(+ a \"b\")");

        Assert.Equal(StepKind.End, recording.Steps[^1].Kind);
        Assert.Contains(recording.Output, o => o.Kind == OutputKind.Error);
        Assert.Contains(recording.Steps, s => s.Line == 2);
        Assert.True(recording.Failed);
    }

    [Fact]
    public async Task AVeryDeepStackIsCutShort_ButItsDepthIsKept()
    {
        var recording = await PlaygroundSession.RecordAsync(
            "(defn down [n]\n  (if (> n 0)\n    (+ 1 (down (- n 1)))\n    0))\n(down 80)", []);

        var deepest = recording.Steps.MaxBy(s => s.Depth)!;
        Assert.Equal(82, deepest.Depth);
        Assert.Equal(50, deepest.Stack.Count);
        Assert.False(recording.Failed);
    }

    [Fact]
    public async Task AProgramsOwnNamesAreShown_ThoughTheDebuggerUsesThemInAFlow()
    {
        var recording = await Record("(defn look [node stats]\n  (str node stats))\n(look 1 2)");

        Assert.Contains(recording.Steps, s => Shown(s.Variables) == "node=1, stats=2");
    }

    [Fact]
    public async Task ALongRunIsRecordedOnlySoFar()
    {
        var recording = await PlaygroundSession.RecordAsync(
            "(defn down [n]\n  (if (> n 0)\n    (down (- n 1))\n    :done))\n(down 500)", [], maxSteps: 20);

        Assert.True(recording.Truncated);
        Assert.Equal(21, recording.Steps.Count);
        Assert.Contains(recording.Output, o => o.Text == ":done");
    }

    [Fact]
    public async Task ALoopThatNeverEndsIsStopped()
    {
        var recording = await PlaygroundSession.RecordAsync("(defn spin [] (spin))\n(spin)", [], maxSteps: 20);

        var error = Assert.Single(recording.Output, o => o.Kind == OutputKind.Error);
        Assert.Equal(
            "Stopped: this ran for too long without finishing. Look for a loop or a recursion that never ends.",
            error.Text);
    }

    [Theory]
    [InlineData("(doseq [f [1 2]]\n  (println f))", "f=1", "f=2")]
    [InlineData("(dotimes [f 2]\n  (println f))", "f=0", "f=1")]
    public async Task ALoopsBodyHasItsOwnLineAndVariable(string source, string first, string second)
    {
        var recording = await PlaygroundSession.RecordAsync(source, ["f"]);

        var body = recording.Steps.Where(s => s.Kind == StepKind.Line && s.Line == 2).ToList();
        Assert.Contains(first, Shown(body[0].Variables));
        Assert.Contains(body, s => Shown(s.Variables).Contains(second));
        Assert.All(body, s => Assert.False(s.Watches[0].Failed));
    }

    [Fact]
    public async Task AForComprehensionShowsNoCallsOfItsOwn()
    {
        var recording = await Record("(for [x [1 2]]\n  (* x x))");

        Assert.All(recording.Steps, s => Assert.Equal(1, s.Depth));
        Assert.Contains(recording.Steps, s => s.Line == 2 && Shown(s.Variables).Contains("x=2"));
    }

    [Fact]
    public async Task ACallThatEndsInTheLibraryStaysOnTheStack_AndReturns()
    {
        var recording = await Record("(defn total [xs]\n  (reduce (fn [a x] (+ a x)) 0 xs))\n(total [1 2 3])");

        Assert.Contains(recording.Steps, s => s.Stack.Contains("(total [1 2 3])") && s.Depth > 2);
        Assert.Contains(recording.Steps, s => s.Returned is { Name: "(total [1 2 3])", Value: "6" });
    }

    [Theory]
    [InlineData("(spin)")]
    [InlineData("(fib 25)")]
    public async Task AWatchThatTakesTooLongFails_AndTheProgramStillRuns(string watch)
    {
        var recording = await PlaygroundSession.RecordAsync(
            "(defn spin [] (spin))\n(defn fib [n] (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))\n(def a 1)", [watch]);

        Assert.False(recording.Failed);
        Assert.Equal("takes too long to work out", recording.Steps[^1].Watches[0].Value);
    }

    [Fact]
    public async Task ALineThatAProcessRunsIsRecorded()
    {
        var recording = await Record(
            "(defn work []\n  (println \"a\"))\n(def p (spawn (fn [] (work))))\n(<! (timeout 500))");

        Assert.Contains(recording.Steps, s => s.Kind == StepKind.Line && s.Line == 2);
    }

    [Fact]
    public async Task AnAsyncCallShowsWhatItWasGiven()
    {
        var recording = await Record("(defn-async fetch [id]\n  (str id))\n(await (fetch 1))");

        Assert.Contains(recording.Steps, s => s.Stack.Contains("(fetch 1)"));
    }

    [Fact]
    public async Task ANameDefinedTwiceIsListedOnce()
    {
        var recording = await Record("(def x 1)\n(def x 2)\n(+ x 1)");

        Assert.Equal("x=2", Shown(recording.Steps[^1].Variables));
    }

    [Fact]
    public async Task OutputWithoutEndIsCutOff()
    {
        var recording = await PlaygroundSession.RecordAsync(
            "(def line (str (vec (range 1000))))\n(defn spin [] (println line) (spin))\n(spin)", [], maxSteps: 20);

        Assert.True(recording.Output.Sum(o => o.Text.Length) < 120_000);
        Assert.Single(recording.Output, o => o.Kind == OutputKind.Truncated);
        Assert.Contains(recording.Output, o => o.Kind == OutputKind.Error);
    }
}
