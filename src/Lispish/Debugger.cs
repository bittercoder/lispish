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

public enum StopReason
{
    Breakpoint,
    Step,
    Pause,

    /// <summary>An item entered a node of a flow that a function breakpoint (<c>flow:name/node</c>) names.</summary>
    FunctionBreakpoint,

    /// <summary>A node of a flow failed on an item, where a breakpoint or the launch asks to stop at that.</summary>
    FlowError,
}

/// <summary>A call that is waiting, or the code that is running, where a program is stopped.</summary>
public sealed class DebugFrame
{
    // A frame that no call makes: where a flow's node is entered, with what the node has to show in its locals.
    internal DebugFrame(string name, string? source, int line, Environment env)
    {
        Name = name;
        Env = env;
        Source = source;
        Line = line;
        Column = 1;
    }

    internal DebugFrame(string name, SourcePosition at, Environment env, bool isLibrary)
    {
        Name = name;
        Env = env;
        _at = at;
        Source = Debugger.SourceOf(at);
        Line = at.HasLocation ? at.Line : 0;
        Column = at.HasLocation ? at.Column : 0;
        IsLibrary = isLibrary;
    }

    private readonly SourcePosition _at;

    // The reader that code typed while stopped here is read by.
    internal ILispReader Reader => SourceStore.Find(_at) is { } text
        ? Debugger.ReaderAt(text, _at)
        : Debugger.ReaderAt(Source, Line);

    /// <summary>The function's name, <c>&lt;lambda&gt;</c> if it has none, or <c>&lt;top-level&gt;</c>.</summary>
    public string Name { get; }

    /// <summary>A file's path, an <see cref="EmbeddedSources"/> id, or the name of the text that was typed. Null if none.</summary>
    public string? Source { get; }

    public int Line { get; }
    public int Column { get; }

    /// <summary>Whether this is code of the language's own, embedded in the assembly.</summary>
    public bool IsLibrary { get; }

    internal Environment Env { get; }

    // The function that this is a call of, what it was given and the code that called it, where those are known.
    internal ClosureValue? Function { get; init; }
    internal IReadOnlyList<SExprBase>? Arguments { get; init; }
    internal List? Call { get; init; }

    // Whether this is a call of a function that the program wrote, rather than one of the language or of a macro.
    internal bool IsProgramCall => Function is { IsHelper: false } function && !Debugger.CarriesOn(function);

    /// <summary>
    /// The names the function has, its parameters and what it has bound with let, and what they hold as written. A lazy
    /// sequence is not read: what it has not produced is shown as "...".
    /// </summary>
    public IReadOnlyList<(string Name, string Value)> Locals() =>
        [.. Env.Locals().Select(b => (b.Name, Debugger.Quietly(() => Blame.Shown(b.Value))))];

    /// <summary>The same, as values.</summary>
    public IReadOnlyList<(string Name, SExprBase Value)> LocalValues() => [.. Env.Locals()];

    /// <summary>Evaluates code in the frame's scope.</summary>
    public SExprBase Evaluate(Evaluator evaluator, SExprBase code) =>
        Debugger.Quietly(() => evaluator.EvalInScope(code, Env));
}

/// <summary>What there is to know of a process, as <c>process-info</c> gives it, when a program is stopped in one.</summary>
public sealed record DebugProcess(long Pid, string? Name, string Status, IReadOnlyList<(string Name, SExprBase Value)> Details)
{
    /// <summary>Whether the stop is on the process's own thread, so that the other processes of that thread are held by it.</summary>
    public bool OnProcessThread { get; init; }
}

/// <summary>A line of control: the program's own, or a process. Where it is, if the program is not stopped in it, is where it waits.</summary>
public sealed record DebugThread(int Id, string Name, long? Pid, IReadOnlyList<DebugFrame> Frames);

public sealed class Stop(StopReason reason, int threadId, IReadOnlyList<DebugFrame> frames, DebugProcess? process = null, string? description = null)
{
    /// <summary>What the stop is about, as the message of the exception that a flow's node failed with.</summary>
    public string? Description { get; } = description;

    public StopReason Reason { get; } = reason;

    /// <summary>1 for the program's own thread, and 1 more than the pid for a process.</summary>
    public int ThreadId { get; } = threadId;

    // The node of a flow that an item has entered, where that is what stopped the program.
    internal (string Flow, string Node, SExprBase Item)? FlowEntry { get; init; }

    /// <summary>The process that is stopped, if one is.</summary>
    public DebugProcess? Process { get; } = process;

    /// <summary>The code that is running, then each call waiting for it, innermost first.</summary>
    public IReadOnlyList<DebugFrame> Frames { get; } = frames;
}

/// <summary>
/// Stops a program at breakpoints and as it is stepped. It is given to an <see cref="Evaluator"/> by creating it with
/// one, and raises <see cref="Stopped"/> on the thread that is running the program, which does not go on until the handler
/// returns what to do next. It is called for one stop at a time. A handler that waits for a person to choose is what makes a
/// debugger of it.
/// </summary>
public sealed partial class Debugger : IDisposable
{
    // The reader in force at a position of a source, or the Lispish one where the source has no such position.
    internal static ILispReader ReaderAt(SourceText text, SourcePosition at) =>
        Fix.OffsetOf(text.Text, at) is { } offset ? SourceReading.At(text, offset) : Readers.Lispish;

    // The same for a line of a file, as the program loaded it. A breakpoint may be set before the program has, when the
    // file is all there is to go by.
    internal static ILispReader ReaderAt(string? source, int line)
    {
        if (source is null) return Readers.Lispish;
        try
        {
            var text = SourcePosition.Loaded(source)
                ?? (File.Exists(source) ? new SourceText(source, File.ReadAllText(source)) : null);
            return text is null ? Readers.Lispish : ReaderAt(text, new SourcePosition(line, 1));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Readers.Lispish;
        }
    }

    private readonly Evaluator _evaluator;
    private volatile Dictionary<string, HashSet<int>> _breakpoints = [];
    private volatile bool _pause;

    [ThreadStatic] private static Flow? t_flow;
    [ThreadStatic] private static bool t_quiet;

    // Set on a thread that a stopped program is waiting for, so that it can't wait for the program in turn.
    [ThreadStatic] internal static bool MustNotWait;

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

    internal sealed class Activation(ClosureValue? function)
    {
        public ClosureValue? Function = function;
        public IReadOnlyList<SExprBase>? Arguments;
        public List? Call;
        public SourcePosition At, UserAt; // where it last was, and where in a program, rather than in the library
        public Environment? Env, UserEnv;
        // The line last reached, and the last in the language's own library: code it expands to comes between a
        // program's lines, and must not make a line that carries on seem a new one.
        public (string? Source, int Line) Last, LastInLibrary;

        public Activation Copy() =>
            new(Function)
            {
                Arguments = Arguments, Call = Call, At = At, Env = Env, UserAt = UserAt, UserEnv = UserEnv, Last = Last,
                LastInLibrary = LastInLibrary,
            };
    }

    /// <summary>
    /// What one line of control has: its calls, and where it is being stepped from. The program has one, each process
    /// has one, and so does each async function that has been called, from the calls that were waiting where it began.
    /// The evaluator takes it with the code across a wait, as it does what else a thread knows of the code.
    /// </summary>
    internal sealed class Flow(Debugger owner, long process, string label)
    {
        public readonly Debugger Owner = owner;
        public readonly long Process = process; // the pid it belongs to, or 0 for the program's own
        public readonly string Label = label;
        public Flow? Parent;
        public List<Activation> Stack = [new(null)];
        public Resume? Mode;
        public int OriginDepth;
        public (string? Source, int Line) Origin;
    }

    internal static object? CurrentFlow => t_flow;

    // What the code that runs next on this thread belongs to. Which flow a process or the program is in, as Threads
    // shows it, is the last that began and has not ended: it is not changed by going back to one.
    internal static void SetFlow(object? flow) => t_flow = (Flow?)flow;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, Flow> _latest = [];

    private Flow State() => t_flow is { } s && s.Owner == this ? s : NewFlow(0, "<top-level>");

    private Flow NewFlow(long process, string label)
    {
        var flow = new Flow(this, process, label);
        t_flow = flow;
        _latest[process] = flow;
        return flow;
    }

    // The code that runs next on this thread is a process. Called as it starts, where nothing of it has been seen.
    internal void BeginProcess(long pid)
    {
        var flow = NewFlow(pid, $"process {pid}");
        if (StepIntoProcesses) flow.Mode = Resume.StepIn;
    }

    // Set by a handler that steps through everything, as a process has not been told by any stop what to do.
    internal bool StepIntoProcesses { get; set; }

    internal void EndProcess(long pid) => _latest.TryRemove(pid, out _);

    // An async function is called. It runs as far as its first wait, on this thread, and then on whichever thread it
    // resumes on, while the code that called it carries on. So it has a line of control of its own, which starts with
    // the calls that were waiting. Gives the one that was running, to be put back when the call has returned.
    internal object? BeginAsync(ClosureValue function, IReadOnlyList<SExprBase> arguments, List? call)
    {
        var parent = t_quiet ? null : State();
        if (parent is null) return null;
        var called = Called(function, parent.Stack[^1]);
        (called.Arguments, called.Call) = (arguments, call);
        var child = new Flow(this, parent.Process, parent.Label)
        {
            Stack = [..parent.Stack.Select(a => a.Copy()), called],
            Parent = parent, Mode = parent.Mode, OriginDepth = parent.OriginDepth, Origin = parent.Origin,
        };
        SetFlow(child);
        _latest[child.Process] = child;
        return parent;
    }

    // An async function has finished. What it was is no longer where its process or the program is, but what called it is.
    internal void EndFlow(object? finished)
    {
        if (finished is not Flow flow) return;
        if (!_latest.TryGetValue(flow.Process, out var latest) || latest != flow) return;
        if (flow.Parent is { } parent) _latest[flow.Process] = parent;
        else _latest.TryRemove(flow.Process, out _);
    }

    internal void ResumeFlow(object? before)
    {
        if (before is not null) SetFlow(before);
    }

    /// <summary>
    /// A function that a program defines has returned, on the thread that was running it. The frames are those of the
    /// calls as they wait, innermost first, and the first is the one that returned.
    /// </summary>
    internal event Action<IReadOnlyList<DebugFrame>, SExprBase>? Returned;

    // A function has been called, from a call written at this place.
    internal void Enter(ClosureValue function, IReadOnlyList<SExprBase> arguments, List? call)
    {
        if (t_quiet) return;
        var stack = State().Stack;
        var activation = Called(function, stack[^1]);
        (activation.Arguments, activation.Call) = (arguments, call);
        stack.Add(activation);
    }

    // A function that no line of a program defines, as the library's own, or one that a macro makes of code written in
    // a program, carries on the line that called it. It is not another time that the line is reached.
    private static Activation Called(ClosureValue function, Activation caller) =>
        new(function) { Last = CarriesOn(function) ? caller.Last : default };

    private static bool IsLibrary(SourcePosition at) => !at.IsKnown;

    internal static bool CarriesOn(ClosureValue function) =>
        IsLibrary(function.DefinedAt) || function.IsMacroBound || Evaluator.IsGensym(function.Name);

    // A tail call: the function takes the place of the one that made it, so there is no more to see of that one.
    internal void Replace(ClosureValue function, IReadOnlyList<SExprBase> arguments)
    {
        if (t_quiet) return;
        var stack = State().Stack;
        var top = stack[^1];
        var carriesOn = CarriesOn(function);
        // A program's function that ends in a call of the library's is still the one to be seen, and to return.
        if (!(carriesOn && !StepIntoLibrary && top.Function is { } current && !CarriesOn(current)))
            (top.Function, top.Arguments) = (function, arguments);
        if (!carriesOn) top.Last = top.LastInLibrary = default;
    }

    // result is null where the function is left by an exception.
    internal void Leave(SExprBase? result)
    {
        if (t_quiet) return;
        var state = State();
        var stack = state.Stack;
        if (stack.Count <= 1) return;
        if (result is not null && Returned is { } returned && stack[^1].Function is { IsHelper: false } function && !CarriesOn(function))
            returned(Frames(state, actualTop: false), result);
        stack.RemoveAt(stack.Count - 1);
    }

    private static int ThreadIdOf(Flow flow) => flow.Process == 0 ? 1 : (int)(1 + flow.Process);

    /// <summary>
    /// The program's own line of control and each process, with the calls each has waiting, so that where a process is
    /// waiting for a message can be seen. What has ended is not listed.
    /// </summary>
    public IReadOnlyList<DebugThread> Threads() =>
    [
        .._latest.Values.OrderBy(f => f.Process).Select(f => new DebugThread(
            ThreadIdOf(f), f.Process == 0 ? "main" : $"process {f.Process}{NameOf(f.Process)}",
            f.Process == 0 ? null : f.Process, Frames(f, actualTop: f == _stopped))),
    ];

    private string NameOf(long pid) => _evaluator.ProcessName(pid) is { } name ? $" ({name})" : "";

    // A list is about to be evaluated, in this scope.
    internal void Evaluating(List list, Environment env)
    {
        if (t_quiet) return;
        var state = State();
        var top = state.Stack[^1];
        var at = list.Position;
        top.At = at;
        top.Env = env;
        if (at.IsKnown)
        {
            top.UserAt = at;
            top.UserEnv = env;
        }
        if (!at.HasLocation) return;

        var key = (SourceOf(at), at.Line);
        var library = EmbeddedSources.IsEmbedded(key.Item1);
        if (key == (library ? top.LastInLibrary : top.Last)) return; // a line stops once, however many forms it has
        if (library) top.LastInLibrary = key;
        else top.Last = key;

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
        StopAt(state, new Stop(why, ThreadIdOf(state), Frames(state, actualTop: true), _evaluator.DebugProcess()), key);
    }

    // Tells the handler of the stop and waits for what to do next, which is then what the line of control does. Processes
    // run on several threads, and one that reaches a stop while another is stopped waits for its turn.
    private void StopAt(Flow state, Stop stop, (string? Source, int Line) key)
    {
        Resume resume;
        lock (_stopping)
        {
            _pause = false;
            _stopped = state;
            try
            {
                resume = Stopped?.Invoke(stop) ?? Resume.Continue;
            }
            finally
            {
                _stopped = null;
            }
        }
        if (resume == Resume.Continue) state.Mode = null;
        else (state.Mode, state.OriginDepth, state.Origin) = (resume, state.Stack.Count, key);
    }

    private readonly Lock _stopping = new();
    private volatile Flow? _stopped; // the flow that is stopped, which is where the code is, not only where it was last in a program

    // Where each call is: for the one that is stopped, where it stopped, and for those waiting, where in a program they
    // called from, so that the language's own code that they are running in the meantime does not hide it.
    private static List<DebugFrame> Frames(Flow state, bool actualTop)
    {
        var frames = new List<DebugFrame>();
        for (var i = state.Stack.Count - 1; i >= 0; i--)
        {
            var activation = state.Stack[i];
            var actual = actualTop && i == state.Stack.Count - 1 || !activation.UserAt.HasLocation;
            var (at, env) = actual ? (activation.At, activation.Env) : (activation.UserAt, activation.UserEnv);
            var name = activation.Function is { } f ? f.Name ?? "<lambda>" : state.Label;
            frames.Add(new DebugFrame(name, at, env ?? new Environment(), EmbeddedSources.IsEmbedded(SourceOf(at)))
            {
                Function = activation.Function, Arguments = activation.Arguments, Call = activation.Call,
            });
        }
        return frames;
    }
}
