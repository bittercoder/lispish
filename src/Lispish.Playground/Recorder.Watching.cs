namespace Lispish.Playground;

// Watches a run through the debugger, stepping into everything, and keeps what each stop had to show.
internal sealed class Recorder : IDisposable
{
    private const int LongestValue = 200;
    private const int LongestUnfolding = 400;
    private const long WatchSteps = 10_000; // a watch is worked out at every step, so it has to be quick
    private const int DeepestStack = 50; // a deep recursion would otherwise make every step enormous

    private readonly Evaluator _evaluator;
    private readonly Debugger _debugger;
    private readonly IReadOnlyList<(string Text, SExprBase? Code)> _watches;
    private readonly List<PlaygroundOutput> _output;
    private readonly int _maxSteps;
    private readonly IReadOnlyList<Symbol> _defined;
    private readonly List<RecordedStep> _steps = [];
    private readonly HashSet<ClosureValue> _recursed = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<RecordedNode> _flow = [];
    private bool _truncated;
    private bool _finished;
    private readonly TreeStore _trees = new();
    private readonly Lock _recording = new();

    public Recorder(Evaluator evaluator, string source, IReadOnlyList<string> watches, List<PlaygroundOutput> output, int maxSteps)
    {
        (_evaluator, _output, _maxSteps) = (evaluator, output, maxSteps);
        _watches = [.. watches.Select(watch => (watch, Read(watch)))];
        _defined = DefinedBy(source);
        _debugger = new Debugger(evaluator) { StepIntoProcesses = true };
        _debugger.Stopped += Stopped;
        _debugger.Returned += Returned;
        _debugger.SetFlowBreakpoints([FlowBreakpoint.Named("flow:*/*")!]);
        _debugger.Pause();
    }

    public void Dispose() => _debugger.Dispose();

    // Processes run on threads of their own, and may still be running when the program has finished.
    public Recording Finish(bool failed)
    {
        lock (_recording)
        {
            var top = new DebugFrame("<top-level>", null, _steps.Count > 0 ? _steps[^1].Line : 0, _evaluator.GlobalScope);
            _steps.Add(Step(StepKind.End, [top]));
            _finished = true;
            return new Recording([.. _steps], [.. _output], _flow, _truncated, failed) { Trees = [.. _trees.Trees] };
        }
    }

    private Resume Stopped(Stop stop)
    {
        lock (_recording)
        {
            if (Full()) return Resume.Continue;
            if (stop.FlowEntry is var (flow, node, item))
            {
                if (_flow.Count == 0) _flow = NodesOf(flow);
                // The frame of the node has names of the debugger's own, of which only the item means anything here.
                _steps.Add(Step(StepKind.Node, stop.Frames, only: "item") with { Node = node, Item = Shown(item) });
            }
            else _steps.Add(Step(StepKind.Line, stop.Frames) with { Unfolded = Unfold(stop.Frames, result: null) });

            return Resume.StepIn;
        }
    }

    private void Returned(IReadOnlyList<DebugFrame> frames, SExprBase result)
    {
        lock (_recording)
        {
            if (Full()) return;
            _steps.Add(Step(StepKind.Return, frames) with
            {
                Returned = new RecordedValue(CallText(frames[0]), Shown(result)), Unfolded = Unfold(frames, result),
            });
        }
    }

    private bool Full()
    {
        if (_finished) return true;
        if (_steps.Count < _maxSteps) return false;
        _truncated = true;
        // The rest of the run goes on unwatched, at full speed.
        _debugger.Returned -= Returned;
        _debugger.SetFlowBreakpoints([]);
        _debugger.Dispose();
        return true;
    }

    private RecordedStep Step(StepKind kind, IReadOnlyList<DebugFrame> frames, string? only = null)
    {
        var shown = frames.Where((frame, i) => i == frames.Count - 1 || frame.IsProgramCall || frame.Function is null)
            .ToList();
        // The line and the names are the innermost frame's even when it is not shown, as with the body of a loop.
        var inner = frames[0];
        IEnumerable<(string Name, SExprBase Value)> variables = inner.LocalValues()
            .Where(l => !Evaluator.IsGensym(l.Name) && (only is null || l.Name == only));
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
            [.. shown.Take(DeepestStack).Select(f => f.Function is null ? f.Name : CallText(f))],
            shown.Count,
            [.. variables.Select(v => Recorded(v.Name, v.Value))],
            [.. _watches.Select(watch => Watch(watch.Text, watch.Code, inner))],
            _output.Count);
    }

    private static SExprBase? Read(string watch)
    {
        try
        {
            return Readers.Lispish.ReadOne(watch);
        }
        catch (ParseException)
        {
            return null;
        }
    }

    private RecordedValue Watch(string watch, SExprBase? code, DebugFrame frame)
    {
        if (code is null) return new RecordedValue(watch, "not a complete expression", Failed: true);
        try
        {
            var value = _evaluator.WithStepsOfItsOwn(WatchSteps, () => frame.Evaluate(_evaluator, code));
            return Recorded(watch, value);
        }
        catch (Exception e) when (StepLimitExceeded.IsIn(e))
        {
            return new RecordedValue(watch, "takes too long to work out", Failed: true);
        }
        catch (Exception e)
        {
            return new RecordedValue(watch, e is EvalException error ? error.Detail : e.Message, Failed: true);
        }
    }

    // A tree's text is cut where a value's is, so it is not written out twice.
    private RecordedValue Recorded(string name, SExprBase value)
    {
        var tree = _trees.Add(value);
        return new RecordedValue(name, tree is { } id ? _trees.Trees[id].Text : Shown(value)) { Tree = tree };
    }

    private static string Shown(SExprBase value) => Debugger.Quietly(() => Blamed.ShownWithin(value, LongestValue));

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
            var forms = new FormsInText(Evaluator.CoreForms, static () => []);
            return
            [
                .. SourceStore.Parse(source, null, ref reader)
                    .OfType<List>()
                    .SelectMany(list => list is { Count: > 1, First: Symbol { Name: "flow" or "pipeline" } }
                        ? [list[1]]
                        : Defining.In(list, forms).Select(defined => defined.Name))
                    .OfType<Symbol>()
                    .DistinctBy(name => name.Name),
            ];
        }
        catch (ParseException)
        {
            return []; // the run says what is wrong
        }
    }
}
