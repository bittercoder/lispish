using System.Collections.Immutable;

namespace Lispish;

// Running a lazy plan a batch of rows at a time, which f/sink does so as to hold no more than a batch of a large file.
// What it gives has to be what f/collect gives. Each step says how its rows flow through it (see Flow): most take a
// batch and give a batch, running the verb on it; the summaries of an f/agg are fed a batch at a time; and the rest need
// every row, so the batches are put together for them.
//
// The columns of a file are typed before the first batch, so they are the same in every batch. A column that an
// expression makes is typed by the values it makes, which could differ between batches. Where a later step reads such a
// column, its step is done to all of the rows at once (see Evaluator.FrameSteadiness.cs), and where none does, the writer
// puts right what was written.
public sealed partial class Evaluator
{
    private const int DefaultBatch = 20_000;

    private enum FrameFlow { Rows, Join, Head, Tail, Summaries, All }

    private static bool Summarises(SExprBase argument) => argument is FrameExpression expression && HasSummary(expression);

    private FrameFlow Flow(FrameStep step)
    {
        var args = step.Arguments;
        switch (step.Verb.Short)
        {
            case "where":
                return Summarises(args[1]) ? FrameFlow.All : FrameFlow.Rows;
            case "with":
                return args.Where((_, i) => i > 0 && i % 2 == 0).Any(Summarises) ? FrameFlow.All : FrameFlow.Rows;
            case "select" or "drop" or "rename" or "drop-missing" or "fill-missing" or "pivot-longer":
                return FrameFlow.Rows;
            case "join":
                return step.Inputs.All(i => i.Schema is not null) && ShapeOfJoin(step).How is "inner" or "left" or "semi" or "anti"
                    ? FrameFlow.Join : FrameFlow.All;
            case "head":
                return FrameFlow.Head;
            case "tail":
                return FrameFlow.Tail;
            case "agg":
                return CanSummariseInBatches(step) ? FrameFlow.Summaries : FrameFlow.All;
            default:
                return FrameFlow.All;
        }
    }

    // What a step keeps beyond the batch it is working on, if anything.
    private string? Holding(FrameStep step, FrameFlow flow)
    {
        switch (flow)
        {
            case FrameFlow.All:
                return "holds every row";
            case FrameFlow.Join:
                return "holds the right side";
            case FrameFlow.Tail:
                var last = RowCount("f/tail", step.Arguments[1]);
                return $"holds the last {Suggest.Plural(last, "row")}";
            case FrameFlow.Summaries:
                var grouped = step.Inputs[0] is FrameStep { Verb.Short: "group-by" };
                var kinds = SummariesOf(step).Select(s => s.Kind).ToHashSet();
                var held = grouped ? "holds a row for each group" : null;
                var values = new System.Collections.Generic.List<string>();
                if (kinds.Contains(FrameSummaryKind.Median)) values.Add("every value for median");
                if (kinds.Contains(FrameSummaryKind.NDistinct)) values.Add("each different value for n-distinct");
                if (values.Count == 0) return held;
                return (held is null ? "holds " : held + " and ") + string.Join(" and ", values);
            default:
                return null;
        }
    }

    private static IEnumerable<(string Name, FrameExpression Expression)> AggregatesOf(FrameStep agg)
    {
        for (var i = 1; i + 1 < agg.Arguments.Length; i += 2)
            yield return (SpelledName(agg.Arguments[i])!, (FrameExpression)agg.Arguments[i + 1]);
    }

    private static IEnumerable<(string Name, FrameExpression Expression)> KeysOf(FrameStep? group)
    {
        if (group is null) yield break;
        for (var i = 1; i + 1 < group.Arguments.Length; i += 2)
        {
            var name = SpelledName(group.Arguments[i])!;
            yield return (name, group.Arguments[i + 1] as FrameExpression
                                ?? new ColumnExpression(name, group.Arguments[i]));
        }
    }

    private static IEnumerable<SummaryExpression> SummariesOf(FrameStep agg)
    {
        static IEnumerable<SummaryExpression> In(FrameExpression expression) =>
            expression is SummaryExpression summary ? [summary] : expression.Parts.SelectMany(In);
        return AggregatesOf(agg).SelectMany(a => In(a.Expression));
    }

    // Whether every value an agg needs of the rows is one that a summary is given, row by row. A column that is read
    // outside a summary is given to a function as all of a group's values, and a summary within a summary needs every
    // row before the outer one can start.
    private static bool CanSummariseInBatches(FrameStep agg)
    {
        static bool Outside(FrameExpression expression) => expression switch
        {
            ColumnExpression => false,
            SummaryExpression { Argument: null } => true,
            SummaryExpression { Argument: var argument } => !HasSummary(argument) && !UsesLocals(argument),
            _ => expression.Parts.All(Outside)
        };

        var group = agg.Inputs[0] is FrameStep { Verb.Short: "group-by" } below ? below : null;
        return KeysOf(group).All(k => !HasSummary(k.Expression)) && AggregatesOf(agg).All(a => Outside(a.Expression));
    }

    // ---- what later steps read

    // Whether a step, or one after it that works a batch at a time, reads a column of the step's input.
    private Func<string, bool> ReadLater(FrameStep step, Func<string, bool> later)
    {
        var args = step.Arguments;
        bool In(SExprBase expression, string name) => Reads(expression) is not { } reads || reads.Contains(name);
        IEnumerable<string> Named(int index) => ItemsOf(args[index]).Select(n => SpelledName(n)!);
        switch (step.Verb.Short)
        {
            case "where":
                return name => In(args[1], name) || later(name);
            case "with":
                return name => args.Where((_, i) => i > 0 && i % 2 == 0).Any(e => In(e, name))
                               || !args.Where((_, i) => i % 2 == 1).Any(n => SpelledName(n) == name) && later(name);
            case "select":
                return name => Named(1).Contains(name) && later(name);
            case "drop":
                return name => !Named(1).Contains(name) && later(name);
            case "rename":
                return name =>
                {
                    var pairs = Named(1).ToList();
                    for (var i = 0; i + 1 < pairs.Count; i += 2)
                        if (pairs[i] == name) return later(pairs[i + 1]);
                    return later(name);
                };
            case "pivot-longer":
                return name => Named(1).Contains(name) || later(name);
            case "join":
                return name => ShapeOfJoin(step).Keys.Any(k => k.Left == name) || later(name);
            default:
                return later;
        }
    }

    // The columns whose type a step works out from the values it is given.
    private IEnumerable<string> MadeBy(FrameStep step)
    {
        var args = step.Arguments;
        return step.Verb.Short switch
        {
            "with" => args.Where((_, i) => i % 2 == 1).Select(n => SpelledName(n)!),
            "fill-missing" => ItemsOf(args[1]).Where((_, i) => i % 2 == 0).Select(n => SpelledName(n)!),
            _ => []
        };
    }

    // Whether the columns a plan makes are known to be of one type whatever rows are read, so that rows which are not
    // wanted need not be.
    private bool TypesAreSteady(FramePlan plan)
    {
        if (plan is not FrameStep step) return true;
        if (step.Inputs.Any(i => i.Schema is null) || step.Is("fill-missing")) return false;
        if (step.Is("with"))
        {
            var sofar = step.Inputs[0].Schema!;
            for (var i = 1; i + 1 < step.Arguments.Length; i += 2)
            {
                var made = (FrameExpression)step.Arguments[i + 1];
                if (!KeepsItsType(made, sofar)) return false;
                sofar = WithColumn(sofar, SpelledName(step.Arguments[i])!, made);
            }
        }

        return step.Inputs.All(TypesAreSteady);
    }

    // ---- what was seen of a column's type

    // The type of a column's values, and for dates whether they have no time. A column with no values says neither.
    private static (FrameType Type, bool Days)? KindOf(FrameColumn column)
    {
        for (var row = 0; row < column.Length; row++)
            if (!column.IsMissing(row))
                return (column.Type, column is FrameColumn.TypedColumn<DateTime> { Days: true });
        return null;
    }

    private static string KindName((FrameType Type, bool Days) kind) => kind.Type switch
    {
        FrameType.Any => "a mixture",
        FrameType.Date => kind.Days ? "a date" : "a date with a time",
        var type => type.Name()
    };

    private static EvalException TwoTypes(string verb, string column, (FrameType, bool) first, (FrameType, bool) second) => Wrong(
        $"{verb}: :{column} is {KindName(first)} in some rows and {KindName(second)} in others, "
        + "so it cannot be read a batch at a time",
        default, "Column of two types", $":{column} does not have one type here",
        first.Item1.IsNumeric() && second.Item1.IsNumeric()
            ? "Make it one type where it is made, such as 0.0 rather than 0, or with (double ...)."
            : "Make every value of it the same type where it is made, such as with (str ...).");

    // ---- streams of batches

    // Where the batch that is being worked on came from, and what has been done to it, so that the line of a file that a
    // step failed on can be found by doing it again a row at a time.
    private sealed class Origin
    {
        public string? Path { get; init; }
        public FrameValue? Batch { get; set; }
        public int[]? Lines { get; set; }
        // Each step that has been done, with the expressions that it works out.
        public System.Collections.Generic.List<(Func<FrameValue, FrameValue> Step, FrameExpression[] Works)> Steps { get; } = [];
    }

    // Made is, for each column that a step has made, the types that it was in the batches as they were made, which are
    // what the whole column is typed by even where later steps drop the rows of one.
    private sealed record Batches(IEnumerable<FrameValue> Rows, Origin Origin)
    {
        public ImmutableDictionary<string, HashSet<(FrameType Type, bool Days)>> Made { get; init; } =
            ImmutableDictionary.Create<string, HashSet<(FrameType Type, bool Days)>>(StringComparer.Ordinal);
    }

    private sealed record Run(int Size, bool SaysLines, string Verb);

    private static IEnumerable<FrameValue> Slices(FrameValue frame, Run run)
    {
        var start = 0;
        do
        {
            yield return frame.Slice(start, Math.Min(run.Size, frame.Height - start));
            start += run.Size;
        } while (start < frame.Height);
    }

    private static Batches Whole(Func<FrameValue> frame, Run run)
    {
        IEnumerable<FrameValue> Rows()
        {
            foreach (var slice in Slices(frame(), run)) yield return slice;
        }

        return new Batches(Rows(), new Origin());
    }

    // Batches put together into one frame.
    private static FrameValue Together(System.Collections.Generic.List<FrameValue> batches, string verb)
    {
        if (batches.Count == 1) return batches[0];
        var columns = ImmutableArray.CreateBuilder<FrameColumn>();
        foreach (var name in batches[0].Columns.Select(c => c.Name))
        {
            var parts = batches.Select(b => (b.Column(name), b.Height)).ToArray();
            var column = FrameJoining.Concat(name, parts!, keepType: true);
            if (column.Type == FrameType.Any)
                RequireExactMixture(verb, name, batches.Select(b => KindOf(b.Column(name)!)));
            columns.Add(column);
        }

        return new FrameValue(columns.ToImmutable(), batches.Sum(b => b.Height));
    }

    // A batch of numbers of which some are doubles has made doubles of its ints, which a column of the whole frame that
    // is a mixture would not have.
    private static void RequireExactMixture(string verb, string name, IEnumerable<(FrameType Type, bool Days)?> kinds)
    {
        var seen = kinds.OfType<(FrameType Type, bool Days)>().ToList();
        if (seen.Any(k => k.Type == FrameType.Double)
            && seen.FirstOrDefault(k => !k.Type.IsNumeric()) is { } other && seen.Any(k => !k.Type.IsNumeric()))
            throw TwoTypes(verb, name, (FrameType.Double, false), other);
    }

    private static FrameValue Gather(Batches batches, Run run) => Together([.. batches.Rows], run.Verb);

    // ---- opening a plan

    private Batches Open(FramePlan plan, IReadOnlySet<string>? wanted, Func<string, bool> later, Run run)
    {
        switch (plan)
        {
            case FrameSource source:
                return Whole(() => source.Frame, run);
            case ScanSource scan:
                return OpenScan(scan, wanted, run);
            case ReaderSource reader:
                return new Batches(Read(reader, wanted, run), new Origin());
        }

        var step = (FrameStep)plan;
        // A join that filters were moved into can only be known to be the same once the types of its keys are.
        if (step.AsWritten is { } written) return Open(written, wanted, later, run);

        var needed = Needed(step, wanted);
        var args = step.Arguments;
        FrameValue Apply(params SExprBase[] frames) =>
            (FrameValue)AtSite(step.Site, () => step.Verb.Run(WithInputs(step.Verb, args, frames)));

        switch (Flow(step))
        {
            case FrameFlow.Rows:
                var rows = Open(step.Inputs[0], needed[0], ReadLater(step, later), run);
                Func<FrameValue, FrameValue> apply = frame => Apply(frame);
                var made = TypesMade(step, rows.Made, ref apply);
                return (step.Verb.Short is "where" or "with" or "fill-missing" or "pivot-longer"
                    ? Steadily(rows, step, later, run, apply)
                    : Mapped(rows, step, run, apply)) with { Made = made };
            case FrameFlow.Join:
                FrameValue? right = null;
                var left = Open(step.Inputs[0], needed[0], ReadLater(step, later), run);
                return Mapped(left, step, run,
                    frame => Apply(frame, right ??= Gather(Open(step.Inputs[1], needed[1], _ => true, run), run)));
            case FrameFlow.Head:
                return Headed(Open(step.Inputs[0], needed[0], _ => true, run), RowCount("f/head", args[1]),
                    TypesAreSteady(step.Inputs[0]));
            case FrameFlow.Tail:
                var last = RowCount("f/tail", args[1]);
                var input = Open(step.Inputs[0], needed[0], _ => true, run);
                return Whole(() => Apply(Gather(new Batches(LastBatches(input.Rows, last), input.Origin), run)), run);
            case FrameFlow.Summaries:
                return Summarised(step, needed[0], run);
            default:
                return Whole(() => Apply([.. step.Inputs.Select((i, n) => (SExprBase)Entire(i, needed[n], run))]), run);
        }
    }

    // The types of the made columns after a step, which the step is made to add to as it makes its columns.
    private static ImmutableDictionary<string, HashSet<(FrameType Type, bool Days)>> TypesMade(FrameStep step,
        ImmutableDictionary<string, HashSet<(FrameType Type, bool Days)>> made, ref Func<FrameValue, FrameValue> apply)
    {
        var args = step.Arguments;
        var names = new System.Collections.Generic.List<string>();
        switch (step.Verb.Short)
        {
            case "rename":
                var pairs = ItemsOf(args[1]).Select(n => SpelledName(n)!).ToList();
                var before = made;
                for (var i = 0; i + 1 < pairs.Count; i += 2) made = made.Remove(pairs[i]);
                for (var i = 0; i + 1 < pairs.Count; i += 2)
                    made = before.TryGetValue(pairs[i], out var moved)
                        ? made.SetItem(pairs[i + 1], moved)
                        : made.Remove(pairs[i + 1]);
                return made;
            case "with":
                names.AddRange(args.Where((_, i) => i % 2 == 1).Select(n => SpelledName(n)!));
                foreach (var name in names) made = made.SetItem(name, []);
                break;
            case "fill-missing":
                // What it fills was made as whatever it already was, too.
                names.AddRange(ItemsOf(args[1]).Where((_, i) => i % 2 == 0).Select(n => SpelledName(n)!));
                foreach (var name in names)
                    if (!made.ContainsKey(name)) made = made.SetItem(name, []);
                break;
            case "pivot-longer":
                var options = Options("f/pivot-longer", args[2], 2, "names-to", "values-to");
                names.Add(options.TryGetValue("values-to", out var given) ? SpelledName(given.Value)! : "value");
                made = made.SetItem(names[0], []);
                break;
            default:
                return made;
        }

        var (inner, record) = (apply, names.Select(n => (Name: n, Kinds: made[n])).ToArray());
        apply = frame =>
        {
            var result = inner(frame);
            foreach (var (name, kinds) in record)
                if (result.Column(name) is { } column && KindOf(column) is { } kind)
                    kinds.Add(kind);
            return result;
        };
        return made;
    }

    // The types that a column was written as, with those it was made as where they only widen what was written: ints
    // among doubles, and days among times.
    private static HashSet<(FrameType Type, bool Days)>? Widened(
        HashSet<(FrameType Type, bool Days)>? written, HashSet<(FrameType Type, bool Days)>? made)
    {
        if (written is null || made is null) return written;
        var both = written.Union(made).ToHashSet();
        return both.All(k => k.Type is FrameType.Int or FrameType.Double) || both.All(k => k.Type == FrameType.Date)
            ? both
            : written;
    }

    // All of the rows of a plan, or for a group-by of them, the groups.
    private SExprBase Entire(FramePlan plan, IReadOnlySet<string>? wanted, Run run)
    {
        if (plan is not FrameStep { Verb.Short: "group-by" } group) return Gather(Open(plan, wanted, _ => true, run), run);
        var frame = Gather(Open(group.Inputs[0], Needed(group, wanted)[0], _ => true, run), run);
        return AtSite(group.Site, () => group.Verb.Run(WithInputs(group.Verb, group.Arguments, [frame])));
    }

    // What fails as a file is read is put where its scan was written.
    private static IEnumerable<FrameValue> Read(ReaderSource source, IReadOnlySet<string>? wanted, Run run)
    {
        using var batches = Placed(source.Site, () => source.Read(wanted, run.Size).GetEnumerator());
        while (Placed(source.Site, () => batches.MoveNext()))
            yield return batches.Current;
    }

    private Batches OpenScan(ScanSource scan, IReadOnlySet<string>? wanted, Run run)
    {
        // Only separated values have a schema before they are read, and can be read a batch at a time.
        if (scan.Schema is null)
            return Whole(() => (FrameValue)AtSite(scan.Site,
                () => ReadFrame("f/scan", scan.Path, scan.Options, wanted, scan.FullPath)), run);

        var origin = new Origin { Path = run.SaysLines ? scan.Path : null };

        IEnumerable<FrameValue> Rows()
        {
            var (format, settings, reading, full) =
                Placed(scan.Site, () => FileToRead("f/scan", scan.Path, scan.Options, scan.FullPath));
            var separator = settings.Separator(format == "tsv" ? '\t' : ',');
            using var file = Placed(scan.Site, () => Reading("f/scan", scan.Path, full, File.OpenRead));
            // A pipe cannot be read twice to find its types, so it is read whole.
            if (!file.CanSeek)
            {
                var whole = Placed(scan.Site,
                    () => Reading("f/scan", scan.Path, full, _ =>
                    {
                        using var text = new StreamReader(file);
                        return FrameCsv.Parse(text, separator, reading, wanted);
                    }));
                foreach (var slice in Slices(whole, run)) yield return slice;
                yield break;
            }

            using var batches = FrameCsv.Batches(file, separator, reading, wanted, run.Size).GetEnumerator();
            while (Placed(scan.Site, () => Reading("f/scan", scan.Path, full, _ => batches.MoveNext())))
            {
                var (frame, lines) = batches.Current;
                (origin.Batch, origin.Lines) = (frame, lines);
                yield return frame;
            }
        }

        return new Batches(Rows(), origin);
    }

    // As AtSite, for what is not a value of Lispish.
    private static T Placed<T>(FrameSite site, Func<T> run)
    {
        T result = default!;
        AtSite(site, () =>
        {
            result = run();
            return NilValue.Instance;
        });
        return result;
    }

    // Each batch with a step done to it. What fails is said with the line of the file it failed on.
    private Batches Mapped(Batches input, FrameStep done, Run run, Func<FrameValue, FrameValue> step)
    {
        var origin = input.Origin;
        origin.Steps.Add((step, Worked(done)));
        var depth = origin.Steps.Count;

        IEnumerable<FrameValue> Rows()
        {
            foreach (var frame in input.Rows) yield return Traced(origin, depth, () => step(frame));
        }

        return new Batches(Rows(), origin);
    }

    private T Traced<T>(Origin origin, int depth, Func<T> step)
    {
        EvalException failure;
        try
        {
            return step();
        }
        catch (EvalException e) when (origin is { Path: not null, Batch: not null, Lines.Length: > 0 })
        {
            failure = e;
        }

        throw failure.OnLine(LineOf(origin, depth));
    }

    // As Mapped, but a step that would not give the same a batch at a time is done to all of the rows at once.
    private Batches Steadily(Batches input, FrameStep step, Func<string, bool> later, Run run,
        Func<FrameValue, FrameValue> apply)
    {
        var origin = input.Origin;
        origin.Steps.Add((apply, Worked(step)));
        var depth = origin.Steps.Count;

        IEnumerable<FrameValue> Rows()
        {
            using var batches = input.Rows.GetEnumerator();
            bool? whole = null;
            while (batches.MoveNext())
            {
                var frame = batches.Current;
                if (whole is null && frame.Height > 0) whole = NeedsEveryRow(step, frame, later);
                if (whole != true)
                {
                    yield return Traced(origin, depth, () => apply(frame));
                    continue;
                }

                var rest = new System.Collections.Generic.List<FrameValue> { frame };
                while (batches.MoveNext()) rest.Add(batches.Current);
                // What fails now is not on the line of the last batch.
                origin.Batch = null;
                foreach (var slice in Slices(apply(Together(rest, run.Verb)), run)) yield return slice;
            }
        }

        return input with { Rows = Rows() };
    }

    private static FrameExpression[] Worked(FrameStep step) => [.. step.Arguments.OfType<FrameExpression>()];

    // Whether working an expression out can call a function of the program's, which may do more than give a value.
    private bool CallsTheProgram(FrameExpression expression) => expression switch
    {
        // One that has not been worked out yet would be called to see.
        ConstantExpression constant => constant.Delayed && constant.Value is null
                                       || constant.Value is { } value && DotNet.IsFunction(value),
        CallExpression { Member: false } call when OperatorOf(call) is null
                                                   && !(call.Written is List { First: Symbol name }
                                                        && IsCore(name.Name, call.Function)) => true,
        _ => expression.Parts.Any(CallsTheProgram)
    };

    // The line of the first row that fails on its own, or else the lines of the batch. A row is tried by doing the steps
    // to it again, which is not done where that would call the program's functions again.
    private string LineOf(Origin origin, int depth)
    {
        var lines = origin.Lines!;
        var repeatable = !origin.Steps.Take(depth).Any(s => s.Works.Any(CallsTheProgram));
        for (var row = 0; repeatable && row < lines.Length; row++)
        {
            var frame = origin.Batch!.Slice(row, 1);
            try
            {
                for (var i = 0; i < depth; i++) frame = origin.Steps[i].Step(frame);
            }
            catch (EvalException)
            {
                return $"line {lines[row]} of {Path.GetFileName(origin.Path)}";
            }
        }

        return $"lines {lines[0]} to {lines[^1]} of {Path.GetFileName(origin.Path)}";
    }

    private static Batches Headed(Batches input, int count, bool mayStop)
    {
        var origin = input.Origin;
        // Done again a row at a time, every row is taken.
        origin.Steps.Add((frame => frame, []));

        IEnumerable<FrameValue> Rows()
        {
            var left = count;
            var given = false;
            foreach (var frame in input.Rows)
            {
                if (left > 0 || !given)
                {
                    var taken = frame.Head(left);
                    left -= taken.Height;
                    given = true;
                    yield return taken;
                }

                if (left == 0 && mayStop) yield break;
            }
        }

        return input with { Rows = Rows() };
    }

    // The batches that hold the last rows, as many of them as the count needs.
    private static IEnumerable<FrameValue> LastBatches(IEnumerable<FrameValue> batches, int count)
    {
        var kept = new Queue<FrameValue>();
        long rows = 0;
        foreach (var batch in batches)
        {
            kept.Enqueue(batch);
            rows += batch.Height;
            while (kept.Count > 1 && rows - kept.Peek().Height >= count) rows -= kept.Dequeue().Height;
        }

        return kept;
    }

    // ---- summaries, a batch at a time

    private static bool Holds(FrameExpression expression, SummaryExpression summary) =>
        ReferenceEquals(expression, summary) || expression.Parts.Any(part => Holds(part, summary));

    private Batches Summarised(FrameStep agg, IReadOnlySet<string>? wanted, Run run)
    {
        var group = agg.Inputs[0] is FrameStep { Verb.Short: "group-by" } below ? below : null;
        var keys = KeysOf(group).ToArray();
        var summaries = SummariesOf(agg).Distinct((IEqualityComparer<SummaryExpression>)ReferenceEqualityComparer.Instance)
            .ToArray();
        // What each is summarising is called, where its type has to be spoken of.
        var named = summaries.Select(s => s.Argument is ColumnExpression column
            ? column.Name
            : AggregatesOf(agg).First(a => Holds(a.Expression, s)).Name).ToArray();
        var read = keys.Select(k => k.Expression).Concat(summaries).Select(e => Reads(e)).ToArray();
        var arguments = summaries.Select(s => s.Argument).ToArray();
        var input = Open(group?.Inputs[0] ?? agg.Inputs[0], group is null ? wanted : Needed(group, wanted)[0],
            name => read.Any(r => r is null || r.Contains(name)), run);
        var site = agg.Site;
        var keySite = group?.Site ?? site;

        // What the keys and the summaries are given in each row of a batch.
        (FrameColumn[] Keys, FrameColumn?[] Values) Evaluate(FrameValue frame) =>
        (
            [.. keys.Select(k => Placed(keySite, () => ValuesOf("f/group-by", frame, k.Expression).Named(k.Name)))],
            [.. summaries.Select(s => s.Argument is null
                ? null
                : Placed(site, () => ValuesOf("f/agg", frame, s.Argument)))]
        );

        var origin = input.Origin;
        origin.Steps.Add((frame =>
        {
            Evaluate(frame);
            return frame;
        }, [.. keys.Select(k => k.Expression), .. arguments.OfType<FrameExpression>()]));
        var depth = origin.Steps.Count;

        FrameValue Result()
        {
            var grouper = new FrameGrouper(keys.Length);
            var groups = new System.Collections.Generic.List<FrameValue>();
            var summarisers = new FrameSummariser?[summaries.Length];
            var last = new FrameColumn?[summaries.Length];
            var shapes = new FrameColumn?[keys.Length];
            var seen = keys.Select(_ => new HashSet<(FrameType Type, bool Days)>()).ToArray();
            // What a summary is given is held until the end where it is not known to be of one type, as the column of
            // all of it is what has to be summarised.
            var held = new System.Collections.Generic.List<(FrameColumn Values, int[] Ids)>?[summaries.Length];
            var decided = false;
            FrameValue? empty = null;

            // A key has the type that all of its values have together, which is told only as they are seen. Where a batch
            // changes it, the keys of the groups so far are made into it too and numbered again, in the same order.
            void Widen(FrameColumn[] batch)
            {
                var found = false;
                var sofar = new FrameColumn[batch.Length];
                for (var i = 0; i < batch.Length; i++)
                {
                    if (KindOf(batch[i]) is { } kind) seen[i].Add(kind);
                    if (shapes[i] is not { } shape)
                    {
                        shapes[i] = batch[i];
                        continue;
                    }

                    var held = Together(groups, run.Verb).Columns[i];
                    var both = FrameJoining.Concat(held.Name, [(held, held.Length), (batch[i], batch[i].Length)], keepType: true);
                    sofar[i] = both.Slice(0, held.Length);
                    batch[i] = both.Slice(held.Length, batch[i].Length);
                    found |= both.Type != shape.Type || IsDays(both) != IsDays(shape);
                    shapes[i] = batch[i];
                }

                if (!found) return;
                var keyed = Together(groups, run.Verb);
                var changed = new FrameValue([.. keyed.Columns.Select((c, i) => sofar[i] ?? c)], keyed.Height);
                groups = [changed];
                grouper = new FrameGrouper(keys.Length);
                grouper.Add(changed.Columns, changed.Height);
                // Two large ints can be one double, and what was summarised of the two groups cannot be put together.
                if (grouper.Count != changed.Height)
                    Placed<int>(keySite,
                        () => throw TwoTypes(run.Verb, keys[0].Name, (FrameType.Int, false), (FrameType.Double, false)));
            }

            void Summarise(int s, FrameColumn? given, int[] ids)
            {
                var summary = summaries[s];
                Placed(site, () => Traced(origin, depth, () => Summarising(summary, "f/agg", given, () =>
                {
                    (summarisers[s] ??= NewSummariser(summary, given)).Add(given, ids, grouper.Count);
                    return 0;
                })));
            }

            using var batches = input.Rows.GetEnumerator();
            while (batches.MoveNext())
            {
                var frame = batches.Current;
                if (!decided && frame.Height > 0)
                {
                    decided = true;
                    Forecast Column(string name) =>
                        frame.Column(name) is { } column ? Forecast.OfColumn(column) : Forecast.Unknown;
                    var forecasts = arguments.Select(a => a is null ? Forecast.Nothing : Predict(a, Column)).ToArray();
                    // Where the values themselves depend on the rows of a batch, the step needs every row at once.
                    if (forecasts.Any(f => !f.Reliable) || keys.Any(k => !Predict(k.Expression, Column).Reliable))
                    {
                        var rest = new System.Collections.Generic.List<FrameValue> { frame };
                        while (batches.MoveNext()) rest.Add(batches.Current);
                        origin.Batch = null;
                        var all = Together(rest, run.Verb);
                        var grouped = group is null
                            ? all
                            : AtSite(group.Site, () => group.Verb.Run(WithInputs(group.Verb, group.Arguments, [all])));
                        return (FrameValue)AtSite(site, () => agg.Verb.Run(WithInputs(agg.Verb, agg.Arguments, [grouped])));
                    }

                    for (var s = 0; s < summaries.Length; s++)
                        if (summaries[s].Kind != FrameSummaryKind.Count && !forecasts[s].Steady)
                            held[s] = [];
                }

                if (empty is null)
                {
                    empty = frame.Head(0);
                    // Which checks the names of the columns, as it is checked when it is done to a whole frame.
                    var none = group is null
                        ? new GroupedFrameValue(empty, [], [], 0)
                        : AtSite(group.Site, () => group.Verb.Run(WithInputs(group.Verb, group.Arguments, [empty])));
                    AtSite(site, () => agg.Verb.Run(WithInputs(agg.Verb, agg.Arguments, [none])));
                }

                var (keyColumns, values) = Traced(origin, depth, () => Evaluate(frame));
                Widen(keyColumns);
                var started = new System.Collections.Generic.List<int>();
                var ids = grouper.Add(keyColumns, frame.Height, started);
                var firsts = started.ToArray();
                if (groups.Count == 0 || firsts.Length > 0)
                    groups.Add(new FrameValue([.. keyColumns.Select(c => c.Take(firsts))], firsts.Length));

                for (var s = 0; s < summaries.Length; s++)
                {
                    var (summary, given) = (summaries[s], values[s]);
                    if (held[s] is { } kept)
                    {
                        kept.Add((given!, ids));
                        continue;
                    }

                    if (given is not null)
                    {
                        last[s] = given;
                        if (KindOf(given) is null) continue;
                    }

                    Summarise(s, given, ids);
                }
            }

            for (var s = 0; s < summaries.Length; s++)
            {
                if (held[s] is not { } kept) continue;
                var given = FrameJoining.Concat(named[s], [.. kept.Select(k => ((FrameColumn?)k.Values, k.Values.Length))],
                    keepType: true);
                if (given.Type == FrameType.Any)
                    Placed(site, () =>
                    {
                        RequireExactMixture(run.Verb, named[s], kept.Select(k => KindOf(k.Values)));
                        return 0;
                    });
                last[s] = given;
                if (KindOf(given) is not null) Summarise(s, given, [.. kept.SelectMany(k => k.Ids)]);
            }

            // With no keys, every row is in one group, which there is even with no rows.
            var count = keys.Length == 0 ? 1 : grouper.Count;
            var done = new Dictionary<SummaryExpression, FrameColumn>(ReferenceEqualityComparer.Instance);
            for (var s = 0; s < summaries.Length; s++)
            {
                var (summary, sample) = (summaries[s], last[s]);
                done[summary] = Placed(site, () => Summarising(summary, "f/agg", sample,
                    () => (summarisers[s] ?? NewSummariser(summary, sample)).Finish(count)));
            }

            for (var i = 0; i < keys.Length; i++)
                Placed(keySite, () =>
                {
                    RequireExactMixture(run.Verb, keys[i].Name, seen[i].Select(k => ((FrameType, bool)?)k));
                    return 0;
                });
            var keyed = keys.Length == 0 ? new FrameValue([], count) : Together(groups, run.Verb);
            var columns = keyed.Columns.ToBuilder();
            foreach (var (name, expression) in AggregatesOf(agg))
                columns.Add(Placed(site, () => Work(expression,
                    new Rows("f/agg", empty!, new Grouping([], count), true) { Summarised = done })).Named(name));
            return new FrameValue(columns.ToImmutable(), count);
        }

        return Whole(Result, run);
    }

    private static bool IsDays(FrameColumn column) => column is FrameColumn.TypedColumn<DateTime> { Days: true };

    // ---- filtering while reading

    // Whether a plan is a CSV or TSV scan followed only by steps that pick rows and columns, among them a filter, so that
    // the rows it drops need never all be held. The columns are those of the file, so it gives exactly what running each
    // step on the whole file would.
    private bool FiltersWhileReading(FrameStep step)
    {
        var filters = false;
        FramePlan node = step;
        while (node is FrameStep { AsWritten: null, Verb.Short: "where" or "select" or "drop" or "rename" or "drop-missing" } below
               && Flow(below) == FrameFlow.Rows)
        {
            filters |= below.Is("where") || below.Is("drop-missing");
            node = below.Inputs[0];
        }

        return filters && node is ScanSource { Schema: not null };
    }
}
