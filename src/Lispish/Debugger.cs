namespace Lispish;

/// <summary>What a program that has stopped is told to do next.</summary>
public enum Resume
{
    /// <summary>Run until the next breakpoint.</summary>
    Continue,

    /// <summary>Stop at the next line reached, in a function that is called or not.</summary>
    StepIn,

    /// <summary>Stop at the next line of this function, or of the one that called it, without stopping in what is called.</summary>
    StepOver,

    /// <summary>Stop in the function that called this one.</summary>
    StepOut,
}

public enum StopReason { Breakpoint, Step, Pause }

/// <summary>A call that is waiting, or the code that is running, where a program is stopped.</summary>
public sealed class DebugFrame
{
    internal DebugFrame(string name, SourcePosition at, Environment env, bool isLibrary)
    {
        Name = name;
        Env = env;
        Source = Debugger.SourceOf(at);
        Line = at.HasLocation ? at.Line : 0;
        Column = at.HasLocation ? at.Column : 0;
        IsLibrary = isLibrary;
    }

    /// <summary>The function's name, <c>&lt;lambda&gt;</c> if it has none, or <c>&lt;top-level&gt;</c>.</summary>
    public string Name { get; }

    /// <summary>A file's path, an <see cref="EmbeddedSources"/> id, or the name of the text that was typed. Null if none.</summary>
    public string? Source { get; }

    public int Line { get; }
    public int Column { get; }

    /// <summary>Whether this is code of the language's own, embedded in the assembly.</summary>
    public bool IsLibrary { get; }

    internal Environment Env { get; }

    /// <summary>The names the function has, its parameters and what it has bound with let, and what they hold as written.</summary>
    public IReadOnlyList<(string Name, string Value)> Locals() =>
        [.. Env.Locals().Select(b => (b.Name, b.Value.ToSyntax()))];

    /// <summary>The same, as values.</summary>
    public IReadOnlyList<(string Name, SExprBase Value)> LocalValues() => [.. Env.Locals()];

    /// <summary>Evaluates code in the frame's scope.</summary>
    public SExprBase Evaluate(Evaluator evaluator, SExprBase code) =>
        Debugger.Quietly(() => evaluator.EvalInScope(code, Env));
}

public sealed class Stop(StopReason reason, int threadId, IReadOnlyList<DebugFrame> frames)
{
    public StopReason Reason { get; } = reason;
    public int ThreadId { get; } = threadId;

    /// <summary>The code that is running, then each call waiting for it, innermost first.</summary>
    public IReadOnlyList<DebugFrame> Frames { get; } = frames;
}

/// <summary>
/// Stops a program at breakpoints and as it is stepped. It is given to an <see cref="Evaluator"/> by creating it with
/// one, and raises <see cref="Stopped"/> on the thread that is running the program, which does not go on until the handler
/// returns what to do next. A handler that waits for a person to choose is what makes a debugger of it.
/// </summary>
public sealed class Debugger : IDisposable
{
    private readonly Evaluator _evaluator;
    private volatile Dictionary<string, HashSet<int>> _breakpoints = [];
    private volatile bool _pause;

    [ThreadStatic] private static ThreadState? t_state;
    [ThreadStatic] private static bool t_quiet;

    public Debugger(Evaluator evaluator)
    {
        _evaluator = evaluator;
        evaluator.Debugger = this;
    }

    /// <summary>Whether stepping goes into the language's own code, as the core library. A breakpoint in it always stops.</summary>
    public bool StepIntoLibrary { get; set; }

    /// <summary>Raised on the thread that stopped. What it returns is what happens next.</summary>
    public event Func<Stop, Resume>? Stopped;

    /// <summary>Replaces the breakpoints of a source, which is a file's path or an <see cref="EmbeddedSources"/> id.</summary>
    public void SetBreakpoints(string source, IEnumerable<int> lines)
    {
        var copy = new Dictionary<string, HashSet<int>>(_breakpoints);
        var set = lines.ToHashSet();
        if (set.Count == 0) copy.Remove(source);
        else copy[source] = set;
        _breakpoints = copy;
    }

    /// <summary>Runs code that is not to be stopped in, as an expression a person asks the value of while stopped.</summary>
    public static T Quietly<T>(Func<T> code)
    {
        var outer = t_quiet;
        t_quiet = true;
        try
        {
            return code();
        }
        finally
        {
            t_quiet = outer;
        }
    }

    /// <summary>Stops at the next line any thread reaches.</summary>
    public void Pause() => _pause = true;

    public void Dispose()
    {
        if (_evaluator.Debugger == this) _evaluator.Debugger = null;
    }

    internal static string? SourceOf(SourcePosition at) =>
        !at.HasLocation ? null : at.SourceId ?? SourceStore.Find(at)?.Name;

    private sealed class Activation(ClosureValue? function)
    {
        public ClosureValue? Function = function;
        public SourcePosition At;
        public Environment? Env;
        public (string? Source, int Line) Last;
    }

    private sealed class ThreadState(Debugger owner)
    {
        public readonly Debugger Owner = owner;
        public readonly List<Activation> Stack = [new(null)];
        public Resume? Mode;
        public int OriginDepth;
        public (string? Source, int Line) Origin;
    }

    private ThreadState State() => t_state is { } s && s.Owner == this ? s : t_state = new ThreadState(this);

    // A function has been called, from a call written at this place.
    internal void Enter(ClosureValue function)
    {
        if (!t_quiet) State().Stack.Add(new Activation(function));
    }

    // A tail call: the function takes the place of the one that made it, so there is no more to see of that one.
    internal void Replace(ClosureValue function)
    {
        if (t_quiet) return;
        var top = State().Stack[^1];
        top.Function = function;
        top.Last = default;
    }

    internal void Leave()
    {
        if (t_quiet) return;
        var stack = State().Stack;
        if (stack.Count > 1) stack.RemoveAt(stack.Count - 1);
    }

    // A list is about to be evaluated, in this scope.
    internal void Evaluating(List list, Environment env)
    {
        if (t_quiet) return;
        var state = State();
        var top = state.Stack[^1];
        var at = list.Position;
        top.At = at;
        top.Env = env;
        if (!at.HasLocation) return;

        var key = (SourceOf(at), at.Line);
        if (key == top.Last) return; // a line stops once, however many forms it has
        top.Last = key;

        var library = EmbeddedSources.IsEmbedded(key.Item1);
        StopReason? reason = null;
        if (key.Item1 is { } source && _breakpoints.TryGetValue(source, out var lines) && lines.Contains(at.Line))
            reason = StopReason.Breakpoint;
        else if (!library || StepIntoLibrary)
        {
            var depth = state.Stack.Count;
            if (_pause) reason = StopReason.Pause;
            else if (state.Mode is { } mode)
                reason = mode switch
                {
                    Resume.StepIn when depth != state.OriginDepth || key != state.Origin => StopReason.Step,
                    Resume.StepOver when depth < state.OriginDepth
                        || depth == state.OriginDepth && key != state.Origin => StopReason.Step,
                    Resume.StepOut when depth < state.OriginDepth => StopReason.Step,
                    _ => null,
                };
        }

        if (reason is not { } why) return;
        _pause = false;
        var resume = Stopped?.Invoke(new Stop(why, System.Environment.CurrentManagedThreadId, Frames(state))) ?? Resume.Continue;
        if (resume == Resume.Continue) state.Mode = null;
        else (state.Mode, state.OriginDepth, state.Origin) = (resume, state.Stack.Count, key);
    }

    private static List<DebugFrame> Frames(ThreadState state)
    {
        var frames = new List<DebugFrame>();
        for (var i = state.Stack.Count - 1; i >= 0; i--)
        {
            var activation = state.Stack[i];
            var name = activation.Function is { } f ? f.Name ?? "<lambda>" : "<top-level>";
            frames.Add(new DebugFrame(
                name, activation.At, activation.Env ?? new Environment(),
                EmbeddedSources.IsEmbedded(SourceOf(activation.At))));
        }
        return frames;
    }
}
