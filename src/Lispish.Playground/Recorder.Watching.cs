namespace Lispish.Playground;

// Watches a run through the debugger, stepping into everything, and keeps what each stop had to show.
internal sealed class Recorder : IDisposable
{
    private const int LongestValue = 200;
    private const int LongestUnfolding = 400;

    private readonly Evaluator _evaluator;
    private readonly Debugger _debugger;
    private readonly IReadOnlyList<string> _watches;
    private readonly List<PlaygroundOutput> _output;
    private readonly int _maxSteps;
    private readonly IReadOnlyList<Symbol> _defined;
    private readonly List<RecordedStep> _steps = [];
    private readonly HashSet<ClosureValue> _recursed = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<RecordedNode> _flow = [];
    private bool _truncated;

    public Recorder(Evaluator evaluator, string source, IReadOnlyList<string> watches, List<PlaygroundOutput> output, int maxSteps)
    {
        (_evaluator, _watches, _output, _maxSteps) = (evaluator, watches, output, maxSteps);
        _defined = DefinedBy(source);
        _debugger = new Debugger(evaluator);
        _debugger.Stopped += Stopped;
        _debugger.Returned += Returned;
        _debugger.SetFlowBreakpoints([FlowBreakpoint.Named("flow:*/*")!]);
        _debugger.Pause();
    }

    public void Dispose() => _debugger.Dispose();

    public Recording Finish()
    {
        var top = new DebugFrame("<top-level>", null, _steps.Count > 0 ? _steps[^1].Line : 0, _evaluator.GlobalScope);
        _steps.Add(Step(StepKind.End, [top]));
        return new Recording(_steps, _output, _flow, _truncated);
    }

    private Resume Stopped(Stop stop)
    {
        if (Full()) return Resume.Continue;
        var top = stop.Frames[0];
        if (stop.Reason is StopReason.FunctionBreakpoint)
        {
            var locals = top.LocalValues().ToDictionary(l => l.Name, l => l.Value);
            if (_flow.Count == 0) _flow = NodesOf(((StringValue)locals["flow"]).Value);
            _steps.Add(Step(StepKind.Node, stop.Frames) with
            {
                Node = ((StringValue)locals["node"]).Value, Item = Shown(locals["item"]),
            });
        }
        else _steps.Add(Step(StepKind.Line, stop.Frames) with { Unfolded = Unfold(stop.Frames, result: null) });

        return Resume.StepIn;
    }

    private void Returned(DebugFrame frame, SExprBase result)
    {
        if (Full()) return;
        var frames = _debugger.Waiting();
        _steps.Add(Step(StepKind.Return, frames) with
        {
            Returned = new RecordedValue(CallText(frame), Shown(result)), Unfolded = Unfold(frames, result),
        });
    }

    private bool Full()
    {
        if (_steps.Count < _maxSteps) return false;
        _truncated = true;
        _debugger.SetFlowBreakpoints([]);
        return true;
    }

    private RecordedStep Step(StepKind kind, IReadOnlyList<DebugFrame> frames)
    {
        var shown = frames.Where((frame, i) => i == frames.Count - 1 || frame.IsProgramCall || frame.Function is null)
            .ToList();
        var inner = shown[0];
        IEnumerable<(string Name, SExprBase Value)> variables = inner.LocalValues()
            .Where(l => !Evaluator.IsGensym(l.Name) && l.Name is not ("attempt" or "flow" or "node" or "stats"));
        if (shown.Count == 1)
        {
            var locals = variables.ToList();
            variables = _defined
                .Select(name => _evaluator.GlobalScope.TryLookup(name, out var value) ? (name.Name, Value: value) : default)
                .Where(global => global.Value is not null && locals.All(local => local.Name != global.Name))
                .Concat(locals);
        }

        return new RecordedStep(
            kind, inner.Line,
            [.. shown.Select(f => new RecordedFrame(f.Name, f.Function is null ? f.Name : CallText(f), f.Line))],
            [.. variables.Select(v => new RecordedValue(v.Name, Shown(v.Value)))],
            [.. _watches.Select(watch => Watch(watch, inner))],
            _output.Count);
    }

    private RecordedValue Watch(string watch, DebugFrame frame)
    {
        try
        {
            var value = frame.Evaluate(_evaluator, Readers.Lispish.ReadOne(watch));
            return new RecordedValue(watch, Shown(value));
        }
        catch (ParseException)
        {
            return new RecordedValue(watch, "not a complete expression", Failed: true);
        }
        catch (Exception e) when (!StepLimitExceeded.IsIn(e))
        {
            return new RecordedValue(watch, e is EvalException error ? error.Detail : e.Message, Failed: true);
        }
    }

    private static string Shown(SExprBase value)
    {
        var text = Debugger.Quietly(() => Blamed.Shown(value));
        return text.Length <= LongestValue ? text : text[..LongestValue] + "…";
    }

    private static string CallText(DebugFrame frame) =>
        $"({string.Join(' ', [frame.Function?.Name ?? "fn", .. (frame.Arguments ?? []).Select(Shown)])})";

    // For a function that is calling itself, the calculation that the waiting calls make around the innermost one.
    private string? Unfold(IReadOnlyList<DebugFrame> frames, SExprBase? result)
    {
        var calls = frames.Where(f => f.IsProgramCall).ToList();
        if (calls.Count == 0 || calls[0].Function is not { Name: { } name } function) return null;
        if (calls.Any(f => !ReferenceEquals(f.Function, function))) return null;
        if (calls.Count > 1) _recursed.Add(function);
        else if (result is null || !_recursed.Contains(function)) return null;

        var text = result is null ? CallText(calls[0]) : Shown(result);
        for (var i = 1; i < calls.Count; i++)
        {
            if (calls[i - 1].Call is not { } call) return null;
            var path = PathTo(call, function.Body);
            if (path is null) return null;
            var around = path.FirstOrDefault(IsFunctionCall) ?? call;
            if (CallsOf(name, around) != 1) return null;
            var locals = calls[i].LocalValues().ToDictionary(l => l.Name, l => l.Value);
            text = Written(around, call, text, locals);
            if (text.Length > LongestUnfolding) return null;
        }

        return text;
    }

    // The lists that hold a form, outermost first and ending with the form, or null if it is not in any of these.
    private static List<List>? PathTo(List wanted, IEnumerable<SExprBase> forms)
    {
        foreach (var list in forms.OfType<List>())
        {
            if (ReferenceEquals(list, wanted)) return [list];
            if (PathTo(wanted, list) is { } path)
            {
                path.Insert(0, list);
                return path;
            }
        }

        return null;
    }

    private bool IsFunctionCall(List list) =>
        list is { IsEmpty: false, First: Symbol head }
        && _evaluator.GlobalScope.TryLookup(head, out var value)
        && value is BuiltinFunction or ClosureValue or GenericFunction;

    private static int CallsOf(string name, SExprBase form) => form is List { IsEmpty: false } list
        ? (list.First is Symbol head && head.Name == name ? 1 : 0) + list.Sum(item => CallsOf(name, item))
        : 0;

    private static string Written(SExprBase form, List hole, string filling, Dictionary<string, SExprBase> locals) =>
        form switch
        {
            _ when ReferenceEquals(form, hole) => filling,
            List list => $"({string.Join(' ', list.Select(item => Written(item, hole, filling, locals)))})",
            Symbol symbol when locals.TryGetValue(symbol.Name, out var value) => Shown(value),
            _ => form.ToSyntax(),
        };

    private IReadOnlyList<RecordedNode> NodesOf(string flow)
    {
        var code = Readers.Lispish.ReadOne(
            $"""
            (vec (map (fn [id]
                        (let [node (get (get {flow} :nodes) id)]
                          (vector (str id) (str (first (get node :form))) (vec (map (fn [edge] (str (get edge :from))) (get node :in))))))
                      (get {flow} :order)))
            """);
        try
        {
            return Debugger.Quietly(() => _evaluator.EvalInScope(code, _evaluator.GlobalScope)) is VectorValue nodes
                ? [.. nodes.Items.Cast<VectorValue>().Select(node => new RecordedNode(
                    Text(node.Items[0]), Text(node.Items[1]), [.. ((VectorValue)node.Items[2]).Items.Select(Text)]))]
                : [];
        }
        catch (EvalException)
        {
            return []; // the flow was given a name of its own, so there is no graph to look up
        }

        static string Text(SExprBase value) => ((StringValue)value).Value;
    }

    // The names that the program's top-level forms define, in the order they are written.
    private static IReadOnlyList<Symbol> DefinedBy(string source)
    {
        try
        {
            ILispReader reader = Readers.Lispish;
            return
            [
                .. SourceStore.Parse(source, null, ref reader)
                    .OfType<List>()
                    .Where(list => list.Count > 1 && list.First is Symbol head
                        && (head.Name.StartsWith("def", StringComparison.Ordinal) || head.Name is "flow" or "pipeline"))
                    .Select(list => list[1])
                    .OfType<Symbol>(),
            ];
        }
        catch (ParseException)
        {
            return []; // the run says what is wrong
        }
    }
}
