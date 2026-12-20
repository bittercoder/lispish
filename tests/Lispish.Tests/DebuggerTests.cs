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
        var evaluator = new Evaluator();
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
    public void AStopHappensOnceEachTimeTheLineIsReached()
    {
        var path = Write(Program);
        var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [2]);
        Assert.Equal(["Breakpoint add program.lsp:2", "Breakpoint add program.lsp:2"], Run(evaluator, path, debugger));
    }

    [Fact]
    public void StepOverStaysInTheFunctionAndMovesToTheNextLine()
    {
        var path = Write(Program);
        var evaluator = new Evaluator();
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
        var evaluator = new Evaluator();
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
        var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints(path, [2]);
        var stops = Run(evaluator, path, debugger, Resume.StepOut, Resume.Continue);
        Assert.Equal("Breakpoint add program.lsp:2", stops[0]);
        Assert.Equal("Step <top-level> program.lsp:4", stops[1]);
    }

    [Fact]
    public void WithNoBreakpointsTheProgramRunsOn()
    {
        var evaluator = new Evaluator();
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
        var evaluator = new Evaluator();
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
        var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator) { StepIntoLibrary = true };
        debugger.SetBreakpoints(path, [2]);
        var stops = Run(evaluator, path, debugger, Resume.StepIn, Resume.Continue);
        Assert.Equal("Step second lists.lsp:3", stops[1]);
    }

    [Fact]
    public void ABreakpointInTheLibraryStopsEvenWhenNotSteppingIntoIt()
    {
        var path = Write("(define a 1)\n(second '(1 2 3))\n");
        var evaluator = new Evaluator();
        var debugger = new Debugger(evaluator);
        debugger.SetBreakpoints("lispish-embedded:/core/lists.lsp", [3]);
        var stops = Run(evaluator, path, debugger);
        Assert.Equal(["Breakpoint second lists.lsp:3"], stops);
    }
}
