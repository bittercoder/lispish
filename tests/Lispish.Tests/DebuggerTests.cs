namespace Lispish.Tests;

public sealed class DebuggerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-debug").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string Write(string text)
    {
        var path = Path.Combine(_folder, "program.lsp");
        File.WriteAllText(path, text);
        return path;
    }

    // Runs a program, answering each stop in turn from the script, and gives where each stop was.
    private static List<string> Run(Evaluator evaluator, string path, Debugger debugger, params Resume[] script)
    {
        var stops = new List<string>();
        var next = 0;
        debugger.Stopped += stop =>
        {
            var top = stop.Frames[0];
            stops.Add($"{stop.Reason} {top.Name} {Path.GetFileName(top.Source)}:{top.Line}");
            return next < script.Length ? script[next++] : Resume.Continue;
        };
        evaluator.EvalFile(path);
        return stops;
    }

    private const string Program = """
        (define (add a b)
          (+ a b))
        (define x (add 1 2))
        (define y (add x 4))
        y
        """;

    [Fact]
    public void ABreakpointStopsInTheFunctionWithItsLocals()
    {
        var path = Write(Program);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [2]);
        IReadOnlyList<(string Name, string Value)>? locals = null;
        IReadOnlyList<string>? stack = null;
        debugger.Stopped += stop =>
        {
            locals ??= stop.Frames[0].Locals();
            stack ??= [..stop.Frames.Select(f => $"{f.Name} {f.Line}")];
            return Resume.Continue;
        };

        evaluator.EvalFile(path);

        Assert.Equal([("a", "1"), ("b", "2")], locals);
        Assert.Equal(["add 2", "<top-level> 3"], stack);
    }

    [Fact]
    public void ADefnWithBindingVectorsStopsWithItsLocals()
    {
        var path = Write("""
            (defn add [a b]
              (let [sum (+ a b)]
                (* sum 1)))
            (def x (add 1 2))
            """);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [3]);
        IReadOnlyList<(string Name, string Value)>? locals = null;
        IReadOnlyList<string>? stack = null;
        debugger.Stopped += stop =>
        {
            locals ??= stop.Frames[0].Locals();
            stack ??= [..stop.Frames.Select(f => $"{f.Name} {f.Line}")];
            return Resume.Continue;
        };

        evaluator.EvalFile(path);

        Assert.Equal([("a", "1"), ("b", "2"), ("sum", "3")], locals!.OrderBy(l => l.Name, StringComparer.Ordinal));
        Assert.Equal(["add 3", "<top-level> 4"], stack);
    }

    [Fact]
    public void AStopHappensOnceEachTimeTheLineIsReached()
    {
        var path = Write(Program);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [2]);
        Assert.Equal(["Breakpoint add program.lsp:2", "Breakpoint add program.lsp:2"], Run(evaluator, path, debugger));
    }

    [Fact]
    public void StepOverStaysInTheFunctionAndMovesToTheNextLine()
    {
        var path = Write(Program);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [3]);
        Assert.Equal(
            ["Breakpoint <top-level> program.lsp:3", "Step <top-level> program.lsp:4"],
            Run(evaluator, path, debugger, Resume.StepOver, Resume.Continue));
    }

    [Fact]
    public void StepInEntersTheCalledFunction()
    {
        var path = Write(Program);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [3]);
        Assert.Equal(
            ["Breakpoint <top-level> program.lsp:3", "Step add program.lsp:2"],
            Run(evaluator, path, debugger, Resume.StepIn, Resume.Continue));
    }

    [Fact]
    public void StepOutReturnsToTheCaller()
    {
        var path = Write(Program);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [2]);
        var stops = Run(evaluator, path, debugger, Resume.StepOut, Resume.Continue);
        Assert.Equal("Breakpoint add program.lsp:2", stops[0]);
        Assert.Equal("Step <top-level> program.lsp:4", stops[1]);
    }

    [Fact]
    public void WithNoBreakpointsTheProgramRunsOn()
    {
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        var stopped = false;
        debugger.Stopped += _ => { stopped = true; return Resume.Continue; };
        Assert.Equal(new IntValue(7), evaluator.EvalFile(Write(Program)));
        Assert.False(stopped);
    }

    [Fact]
    public void SteppingInToTheLibraryIsSkippedUnlessAsked()
    {
        var path = Write("(define a 1)\n(second '(1 2 3))\n(define b 2)\n");
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [2]);
        Assert.Equal(
            ["Breakpoint <top-level> program.lsp:2", "Step <top-level> program.lsp:3"],
            Run(evaluator, path, debugger, Resume.StepIn, Resume.Continue));
    }

    [Fact]
    public void SteppingInToTheLibraryCanBeAskedFor()
    {
        var path = Write("(define a 1)\n(second '(1 2 3))\n(define b 2)\n");
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator) { StepIntoLibrary = true };
        debugger.SetBreakpoints(path, [2]);
        var stops = Run(evaluator, path, debugger, Resume.StepIn, Resume.Continue);
        Assert.Equal("Step second lists.lsp:4", stops[1]);
    }

    [Fact]
    public void ABreakpointInTheLibraryStopsEvenWhenNotSteppingIntoIt()
    {
        var path = Write("(define a 1)\n(second '(1 2 3))\n");
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints("lispish-embedded:/core/lists.lsp", [4]);
        var stops = Run(evaluator, path, debugger);
        Assert.Equal(["Breakpoint second lists.lsp:4"], stops);
    }
}

internal static class DebuggerPrograms
{
    // Waits, a turn at a time, until a process is waiting in receive, as it is not when it has only been started or has
    // given up its turn at some call, and fails if that does not come to be, rather than waiting for ever.
    public const string WaitUntilWaiting = """
        (define-async (wait-until-waiting pid)
          (let (tries 0)
            (while (not (= :waiting (get (await (process-info pid)) :status)))
              (when (> tries 10000) (throw "the process never waited"))
              (set! tries (+ tries 1))
              (await (System.Threading.Tasks.Task:Delay 1)))))
        """;
}

public sealed class DebuggerAsyncTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-debug-async").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string Write(string text)
    {
        var path = Path.Combine(_folder, "program.lsp");
        File.WriteAllText(path, text);
        return path;
    }

    // Each stop as "name line (frame names)", answering with the script, then Continue.
    private static List<string> Run(string path, Action<Debugger> setup, params Resume[] script)
    {
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        setup(debugger);
        var stops = new List<string>();
        var next = 0;
        debugger.Stopped += stop =>
        {
            lock (stops)
                stops.Add($"{stop.Frames[0].Name}:{stop.Frames[0].Line} [{string.Join(" < ", stop.Frames.Select(f => f.Name))}]");
            return next < script.Length ? script[next++] : Resume.Continue;
        };
        evaluator.EvalFile(path);
        return stops;
    }

    [Fact]
    public void ABreakpointInAnAsyncFunctionStops()
    {
        var path = Write("""
            (define-async (work x)
              (await (System.Threading.Tasks.Task:Delay 5))
              (+ x 1))
            (await (work 1))
            """);
        var stops = Run(path, d => d.SetBreakpoints(path, [3]));
        Assert.Equal(["work:3 [work < <top-level>]"], stops);
    }

    [Fact]
    public void AnAsyncFunctionKeepsItsFramesAcrossAnAwait()
    {
        var path = Write("""
            (define-async (inner x)
              (await (System.Threading.Tasks.Task:Delay 5))
              (+ x 1))
            (define-async (outer x)
              (let (y (await (inner x)))
                (* y 2)))
            (await (outer 1))
            """);
        var stops = Run(path, d => d.SetBreakpoints(path, [3, 6]));
        Assert.Equal(["inner:3 [inner < outer < <top-level>]", "outer:6 [outer < <top-level>]"], stops);
    }

    [Fact]
    public void SteppingGoesThroughTheFormsThatWait()
    {
        var path = Write("""
            (define-async (work x)
              (define a
                (await (System.Threading.Tasks.Task:FromResult x)))
              (if (and a
                       (or false (await (System.Threading.Tasks.Task:FromResult true))))
                  (let (b (await (System.Threading.Tasks.Task:FromResult a))
                        c (+ b 1))
                    (try
                      (await (System.Threading.Tasks.Task:Delay 5))
                      (+ c 1)
                      (finally
                        (println c))))
                  0))
            (await (work 1))
            """);
        var stops = Run(path, d => d.SetBreakpoints(path, [2]),
            Enumerable.Repeat(Resume.StepOver, 30).ToArray());
        Assert.Equal(
            new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 12 }.Select(line => $"work:{line} [work < <top-level>]"), stops);
    }

    [Fact]
    public void ProcessesThatTakeTurnsKeepTheirOwnFrames()
    {
        var path = Write("""
            (define-async (handle name)
              (receive :go (println name)))
            (define a (spawn (async-lambda () (await (handle "a")))))
            (define b (spawn (async-lambda () (await (handle "b")))))
            (send b :go)
            (send a :go)
            (await (wait-exit a))
            (await (wait-exit b))
            """);
        var stops = Run(path, d => d.SetBreakpoints(path, [2]));
        Assert.Equal(2, stops.Count);
        Assert.All(stops, s => Assert.StartsWith("handle:2 [handle < process ", s));
    }

    [Fact]
    public void AMessageThatWakesAReceiveIsLookedAtWithoutStoppingInTheLineThatWaits()
    {
        // The worker is waiting in receive when the message arrives, which the helper makes sure of by asking.
        var path = Write($"""
            (define-async (handle)
              (receive :go (println "went")))
            {DebuggerPrograms.WaitUntilWaiting}
            (define worker (spawn (async-lambda () (await (handle)))))
            (define helper (spawn (async-lambda ()
              (await (wait-until-waiting worker))
              (send worker :go))))
            (await (wait-exit worker))
            """);
        var stops = Run(path, d => d.SetBreakpoints(path, [2]));
        Assert.Single(stops);
        Assert.StartsWith("handle:2 [handle < process ", stops[0]);
    }
}

public sealed class DebuggerProcessTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-debug-proc").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string Write(string text)
    {
        var path = Path.Combine(_folder, "program.lsp");
        File.WriteAllText(path, text);
        return path;
    }

    private const string TwoWorkers = """
        (define-async (handle name)
          (receive :go (println "got" name))
          (println name))
        (define a (spawn (async-lambda () (await (handle "a")))))
        (define b (spawn (async-lambda () (await (handle "b")))))
        (send b :go)
        (await (wait-exit b))
        (send a :go)
        (await (wait-exit a))
        """;

    [Fact]
    public void AProcessKeepsItsOwnFramesAcrossTheTurnsOthersTake()
    {
        var path = Write(TwoWorkers);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [3]);
        var stops = new List<(string Frames, long? Pid, string Name, IReadOnlyList<string> Others)>();
        debugger.Stopped += stop =>
        {
            lock (stops)
                stops.Add((string.Join(" < ", stop.Frames.Select(f => f.Name)), stop.Process?.Pid, stop.Frames[0].Locals()[0].Value,
                    [..debugger.Threads().Select(t => $"{t.Name}: {string.Join(" < ", t.Frames.Select(f => $"{f.Name}:{f.Line}"))}")]));
            return Resume.Continue;
        };

        evaluator.EvalFile(path);

        Assert.Equal(2, stops.Count);
        // b was sent its message first, so it is the first to carry on, and each stop is in the process that carried on.
        Assert.Equal("\"b\"", stops[0].Name);
        Assert.Equal("\"a\"", stops[1].Name);
        Assert.All(stops, s => Assert.Matches(@"^handle < process \d+$", s.Frames));
        Assert.NotEqual(stops[0].Pid, stops[1].Pid);
    }

    [Fact]
    public void TheThreadsShowWhereEachProcessWaits()
    {
        // The program carries on only when a is waiting in receive, which it asks of the process, as a process may give
        // up its turn at any call and has not necessarily got there because it has been running for a while.
        var path = Write($"""
            (define-async (handle name)
              (receive :go (println "got" name))
              (println name))
            {DebuggerPrograms.WaitUntilWaiting}
            (define a (spawn (async-lambda () (await (handle "a")))))
            (define b (spawn (async-lambda () (await (handle "b")))))
            (await (wait-until-waiting a))
            (send b :go)
            (await (wait-exit b))
            (send a :go)
            (await (wait-exit a))
            """);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [3]);
        IReadOnlyList<DebugThread>? threads = null;
        debugger.Stopped += stop => { threads ??= debugger.Threads(); return Resume.Continue; };

        evaluator.EvalFile(path);

        Assert.NotNull(threads);
        // b has carried on and is stopped on line 3, and a is still waiting in receive on line 2.
        var waiting = threads!.Single(t => t.Name.StartsWith("process") && t.Frames[0].Line == 2);
        Assert.Equal(["handle", "process " + waiting.Pid], [..waiting.Frames.Select(f => f.Name)]);
        Assert.Contains(threads, t => t.Name == "main");
    }

    [Fact]
    public void AStopInAProcessSaysWhatTheProcessIs()
    {
        var path = Write(TwoWorkers);
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [3]);
        DebugProcess? process = null;
        debugger.Stopped += stop => { process ??= stop.Process; return Resume.Continue; };

        evaluator.EvalFile(path);

        Assert.NotNull(process);
        var details = process!.Details.ToDictionary(d => d.Name, d => d.Value.ToSyntax());
        Assert.Equal("running", process.Status);
        Assert.Equal("0", details["mailbox-length"]);
        Assert.Equal("()", details["mailbox"]);
        Assert.Contains("parent", details.Keys);
        Assert.Contains("links", details.Keys);
    }

    [Fact]
    public void TheProgramsOwnStopsAreNotInAProcess()
    {
        var path = Write("(define x 1)\n(define y 2)\n");
        using var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [2]);
        Stop? seen = null;
        debugger.Stopped += stop => { seen = stop; return Resume.Continue; };
        evaluator.EvalFile(path);
        Assert.Null(seen!.Process);
        Assert.Equal(1, seen.ThreadId);
    }

    // With more than one process thread, two processes can reach breakpoints at once.
    [Fact]
    public async Task TheHandlerIsCalledForOneStopAtATime()
    {
        var path = Write("""
            (define (work)
              (+ 1 1))
            (define a (spawn work))
            (define b (spawn work))
            (await (wait-exit a))
            (await (wait-exit b))
            """);
        using var evaluator = new Evaluator { ProcessThreads = 2 };
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [2]);
        using var second = new SemaphoreSlim(0);
        var inside = 0;
        var most = 0;
        var stops = 0;
        debugger.Stopped += _ =>
        {
            Interlocked.Increment(ref stops);
            var now = Interlocked.Increment(ref inside);
            if (now > 1) second.Release();
            else second.Wait(TimeSpan.FromMilliseconds(500)); // time for the other process to get here
            InterlockedMax(ref most, now);
            Interlocked.Decrement(ref inside);
            return Resume.Continue;
        };

        await Task.Run(() => evaluator.EvalFile(path), TestContext.Current.CancellationToken);

        Assert.Equal(2, stops);
        Assert.Equal(1, most);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen) { }
    }
}
