using System.Globalization;

namespace Lispish;

/// <summary>
/// A breakpoint on a node of a flow: it stops when an item enters the node, before the node's function runs, or, for an
/// error breakpoint, when the node's function fails on an item. It names the node by <c>flow:name/node</c> (a function
/// breakpoint, where either may be <c>*</c> and an error breakpoint ends in <c>!error</c>), or by the line in a file on
/// which the node is written.
/// </summary>
public sealed class FlowBreakpoint
{
    private SExprBase? _condition;
    private int _hits;

    private FlowBreakpoint(string? flow, string? node, string? source, int line, string? condition, string? hitCondition, bool onError)
    {
        (Flow, Node, Source, Line, Condition, HitCondition, OnError) = (flow, node, source, line, condition, hitCondition, onError);
    }

    public string? Flow { get; }
    public string? Node { get; }
    public string? Source { get; }
    public int Line { get; }

    /// <summary>An expression that is evaluated with the item as <c>item</c>, and must be true for the breakpoint to count.</summary>
    public string? Condition { get; }

    /// <summary>When, of the times the breakpoint counts, it stops: <c>3</c>, <c>==3</c>, <c>&gt;=3</c>, <c>&gt;3</c>, <c>&lt;3</c>, <c>&lt;=3</c> or <c>%3</c>.</summary>
    public string? HitCondition { get; }

    public bool OnError { get; }

    /// <summary>The breakpoint of a name such as <c>flow:orders/validate</c>, or <c>flow:orders/validate!error</c>. Null if it is not one.</summary>
    public static FlowBreakpoint? Named(string name, string? condition = null, string? hitCondition = null)
    {
        const string prefix = "flow:";
        const string error = "!error";
        name = name.Trim();
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var rest = name[prefix.Length..];
        var onError = rest.EndsWith(error, StringComparison.Ordinal);
        if (onError) rest = rest[..^error.Length];
        var slash = rest.IndexOf('/');
        if (slash <= 0 || slash == rest.Length - 1) return null;
        return new FlowBreakpoint(rest[..slash], rest[(slash + 1)..], null, 0, Blank(condition), Blank(hitCondition), onError);
    }

    /// <summary>The breakpoint of a node that is written on a line of a source.</summary>
    public static FlowBreakpoint AtLine(string source, int line, string? condition = null, string? hitCondition = null) =>
        new(null, null, source, line, Blank(condition), Blank(hitCondition), false);

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    internal bool Matches(string flow, string node, string? loc)
    {
        if (OnError) return false;
        if (Source is not null) return LocIs(loc, Source, Line);
        return (Flow == "*" || Flow == flow) && (Node == "*" || Node == node);
    }

    internal bool MatchesError(string flow, string node) => OnError && (Flow == "*" || Flow == flow) && (Node == "*" || Node == node);

    private static bool LocIs(string? loc, string source, int line)
    {
        if (loc is null || loc.LastIndexOf(':') is not (> 0 and var colon)) return false;
        return int.TryParse(loc.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var at) && at == line
            && string.Equals(loc[..colon], source, StringComparison.Ordinal);
    }

    // Whether the condition holds for the item, as a person who wrote a condition that fails would want: it does.
    internal bool Holds(Evaluator evaluator, SExprBase item)
    {
        if (Condition is null) return true;
        try
        {
            _condition ??= Parser.Parse(Condition);
            var scope = new Environment(evaluator.GlobalScope);
            scope.Define("item", item);
            return Evaluator.IsTruthy(Debugger.Quietly(() => evaluator.EvalInScope(_condition, scope)));
        }
        catch (Exception e) when (e is EvalException or ParseException)
        {
            return true;
        }
    }

    // Counts a time the breakpoint counted, and says whether it stops now.
    internal bool Hit()
    {
        var count = Interlocked.Increment(ref _hits);
        if (HitCondition is not { } text) return true;
        text = text.Trim();
        var number = text.TrimStart('=', '<', '>', '%').Trim();
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return true;
        var op = text[..(text.Length - number.Length)].Trim();
        return op switch
        {
            "" or "==" or "=" => count == n,
            ">=" => count >= n,
            ">" => count > n,
            "<=" => count <= n,
            "<" => count < n,
            "%" => n > 0 && count % n == 0,
            _ => true,
        };
    }
}

/// <summary>An item stepped through a paused flow has reached a node, or the end of its path.</summary>
/// <param name="Flow">The id of the flow.</param>
/// <param name="From">The node whose function the item has just been through.</param>
/// <param name="Node">The node the item waits at now, or null if its path has ended.</param>
/// <param name="Item">The item as written, cut short.</param>
/// <param name="Path">The nodes the step took the item through, in order.</param>
public sealed record FlowStep(long Flow, string? From, string? Node, string Item, IReadOnlyList<string> Path);

public sealed partial class Debugger
{
    private volatile FlowBreakpoint[] _flowFunctions = [];
    private volatile Dictionary<string, FlowBreakpoint[]> _flowLines = [];
    private volatile FlowBreakpoint[] _flowAll = [];
    private volatile bool _flowStepping;
    private volatile bool _breakOnFlowError;

    /// <summary>Raised, on a thread of the program, when an item that is stepped through a flow has reached a node or the end of its path.</summary>
    public event Action<FlowStep>? FlowStepped;

    /// <summary>
    /// Whether a flow has to tell this debugger of each item that enters a node: there are breakpoints on nodes or a flow is
    /// being stepped. When it is not, a flow does not so much as look: this is the one check it makes of each item.
    /// </summary>
    public bool FlowActive => _flowAll.Length > 0 || _flowStepping || _breakOnFlowError;

    /// <summary>Stops at every node that fails on an item, as an error breakpoint on every node does.</summary>
    public bool BreakOnFlowError
    {
        get => _breakOnFlowError;
        set => _breakOnFlowError = value;
    }

    /// <summary>Makes flows that are stepped (<c>flow/%step!</c>) tell of each item: the adapter calls it before the first step.</summary>
    public void EnableFlowStepping() => _flowStepping = true;

    /// <summary>Replaces the function breakpoints (<see cref="FlowBreakpoint.Named"/>).</summary>
    public void SetFlowBreakpoints(IEnumerable<FlowBreakpoint> breakpoints)
    {
        _flowFunctions = [.. breakpoints];
        Rebuild();
    }

    /// <summary>Replaces the breakpoints on the lines of a source on which a node of a flow is written.</summary>
    public void SetFlowLineBreakpoints(string source, IEnumerable<FlowBreakpoint> breakpoints)
    {
        var copy = new Dictionary<string, FlowBreakpoint[]>(_flowLines);
        var list = breakpoints.ToArray();
        if (list.Length == 0) copy.Remove(source);
        else copy[source] = list;
        _flowLines = copy;
        Rebuild();
    }

    private void Rebuild() => _flowAll = [.._flowFunctions, .._flowLines.Values.SelectMany(b => b)];

    internal void FlowHasStepped(FlowStep step) => FlowStepped?.Invoke(step);

    // An item has entered a node, before its function runs.
    internal void FlowNodeEntered(string flow, string node, string? loc, SExprBase item, Func<SExprBase> stats)
    {
        if (t_quiet) return;
        var all = _flowAll;
        FlowBreakpoint? stopAt = null;
        foreach (var breakpoint in all)
            if (breakpoint.Matches(flow, node, loc) && breakpoint.Holds(_evaluator, item) && breakpoint.Hit() && stopAt is null)
                stopAt = breakpoint;
        if (stopAt is null) return;

        var locals = new Environment(_evaluator.GlobalScope);
        locals.Define("item", item);
        locals.Define("attempt", new IntValue(1));
        locals.Define("node", new StringValue(node));
        locals.Define("flow", new StringValue(flow));
        locals.Define("stats", Quietly(stats));
        Halt(flow, node, loc, locals, stopAt.Source is null ? StopReason.FunctionBreakpoint : StopReason.Breakpoint, null);
    }

    // A node's function has failed on an item.
    internal void FlowNodeFailed(string flow, string node, string? loc, SExprBase item, SExprBase error, long attempt, string message)
    {
        if (t_quiet) return;
        var stop = _breakOnFlowError;
        foreach (var breakpoint in _flowAll)
            if (breakpoint.MatchesError(flow, node) && breakpoint.Holds(_evaluator, item) && breakpoint.Hit())
                stop = true;
        if (!stop) return;

        var locals = new Environment(_evaluator.GlobalScope);
        locals.Define("item", item);
        locals.Define("attempt", new IntValue(attempt));
        locals.Define("error", error);
        locals.Define("message", new StringValue(message));
        locals.Define("node", new StringValue(node));
        locals.Define("flow", new StringValue(flow));
        Halt(flow, node, loc, locals, StopReason.FlowError, message);
    }

    private void Halt(string flow, string node, string? loc, Environment locals, StopReason reason, string? description)
    {
        var state = State();
        var (source, line) = SplitLoc(loc);
        var frames = new List<DebugFrame> { new($"flow {flow}/{node}", source, line, locals) };
        frames.AddRange(Frames(state, actualTop: true));
        StopAt(state, new Stop(reason, ThreadIdOf(state), frames, _evaluator.DebugProcess(), description), default);
    }

    private static (string? Source, int Line) SplitLoc(string? loc)
    {
        if (loc is null || loc.LastIndexOf(':') is not (> 0 and var colon)) return (null, 0);
        return int.TryParse(loc.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var line) ? (loc[..colon], line) : (null, 0);
    }
}
