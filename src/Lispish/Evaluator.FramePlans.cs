using System.Collections.Immutable;

namespace Lispish;

// Lazy plans (see Frames/FramePlan.cs). A verb given a plan makes a step of it, which is checked there against the
// columns that are known, and run by f/collect with the same code that runs it on a frame. What is done to the plan
// first, to read and keep less, is in Evaluator.FrameOptimizer.cs.
public sealed partial class Evaluator
{
    // Where the verb that is about to run was called by the program.
    [ThreadStatic] private static FrameSite t_site;

    // A verb's own call, or where that is in the library, the call of the library's function.
    private static void NoteSite(List? call, SourcePosition at, Environment env) =>
        t_site = at.IsKnown ? new FrameSite(call, at) : new FrameSite(env.Call, env.CalledAt);

    private void DefineFrameVerb(string builtin, string name, Func<IReadOnlyList<SExprBase>, SExprBase> run,
        Parameter[] signature, string doc)
    {
        var verb = new FrameVerb(name, run);
        _core.Define(builtin, new BuiltinFunction(builtin, (args, _) =>
        {
            var site = t_site;
            t_site = default;
            return FrameInputs(verb, args).Any(f => f is LazyFrameValue) ? PlanStep(verb, args, site) : run(args);
        }) { Signature = new CallSignature(builtin, signature), Doc = doc, KnowsSite = true });
    }

    private void DefineFramePlans()
    {
        DefineBuiltin("%frame-lazy", args => args[0] is LazyFrameValue plan
                ? plan
                : new LazyFrameValue(SourceOf(AsFrame("f/lazy", args[0]))),
            signature: ["frame"], doc: "A lazy plan that starts from a frame.");
        _core.Define("%frame-scan", new BuiltinFunction("%frame-scan", (args, _) =>
        {
            var site = t_site;
            t_site = default;
            return Scan(PathOf("f/scan", args[0], 0), args[1], site);
        }) { Signature = new CallSignature("%frame-scan", ["path", "options"]), Doc = "A lazy plan that reads a file.", KnowsSite = true });
        DefineBuiltin("%frame-collect", args => args[0] switch
            {
                LazyFrameValue plan => Execute(Optimize(plan.Plan), null),
                FrameValue or GroupedFrameValue => args[0],
                var other => throw NotAPlan("f/collect", other)
            },
            signature: ["plan"], doc: "Runs a lazy plan.");
        DefineBuiltin("%frame-plan-text", args => args[0] is LazyFrameValue plan
                ? new StringValue(Explained(Optimize(plan.Plan)))
                : throw NotAPlan("f/explain", args[0]),
            signature: ["plan"], doc: "What a lazy plan would do, as text.");
    }

    private static EvalException NotAPlan(string function, SExprBase value) =>
        About($"{function}: expected a lazy plan, but was given {Blame.Shown(value)}", Spot.Arg(0), "Expected a lazy plan",
            value is FrameValue ? "this is a frame, which has already run" : $"this is {Blame.Describe(value)}",
            value is StringValue
                ? "To plan the reading of a file, use (f/scan path)."
                : "Make a plan with f/scan, or with f/lazy from a frame.");

    private static FrameSource SourceOf(FrameValue frame) => new(frame) { Schema = frame.Head(0) };

    // Whether nothing a plan holds can be changed: its frames, the values of its arguments and what its expressions read.
    internal static bool IsImmutablePlan(FramePlan plan) => plan switch
    {
        FrameSource source => source.Frame.IsImmutable,
        FrameStep step => step.Inputs.All(IsImmutablePlan) && step.Arguments.All(Holds),
        _ => true
    };

    private static bool Holds(SExprBase value) => value switch
    {
        ConstantExpression constant => IsImmutable(constant.Value ?? constant.Source),
        CallExpression call => IsImmutable(call.Function) && call.Arguments.All(Holds),
        FrameExpression expression => expression.Parts.All(Holds),
        _ => IsImmutable(value)
    };

    // ---- scanning

    private LazyFrameValue Scan(string path, SExprBase options, FrameSite site)
    {
        const string function = "f/scan";
        var (format, settings, reading, full) = FileToRead(function, path, options);
        if (format is not ("csv" or "tsv")) return new LazyFrameValue(new ScanSource(path, full, options) { Site = site });

        var separator = settings.Separator(format == "tsv" ? '\t' : ',');
        var names = Reading(function, path, full, file =>
        {
            using var input = new StreamReader(file);
            return FrameCsv.Header(input, separator, function, reading.LongestRecord);
        });
        FrameText.RequireColumns(reading, names);
        var columns = names.Select(name => NoCells(name, reading.Types.TryGetValue(name, out var type) ? type
            : reading.Infer ? FrameType.Any : FrameType.String));
        return new LazyFrameValue(new ScanSource(path, full, options)
        {
            Site = site, Schema = new FrameValue([.. columns], 0),
            FromText = reading.Infer
                ? names.Where(n => !reading.Types.ContainsKey(n)).ToImmutableHashSet(StringComparer.Ordinal)
                : ImmutableHashSet<string>.Empty
        });
    }

    private static FrameColumn NoCells(string name, FrameType type) => type switch
    {
        FrameType.Int => FrameColumn.Ints(name, [], null),
        FrameType.Double => FrameColumn.Doubles(name, [], null),
        FrameType.Decimal => FrameColumn.Decimals(name, [], null),
        FrameType.String => FrameColumn.Strings(name, [], null),
        FrameType.Bool => FrameColumn.Bools(name, [], null),
        FrameType.Date => FrameColumn.Dates(name, [], null, true),
        _ => FrameColumn.Any(name, [])
    };

    // ---- making a step

    // The frames among a verb's arguments, which for f/append are the items of its one argument.
    private static IReadOnlyList<SExprBase> FrameInputs(FrameVerb verb, IReadOnlyList<SExprBase> args) =>
        verb.Short == "append" ? ItemsOf(args[0]) : verb.Short == "join" ? [args[0], args[1]] : [args[0]];

    private static SExprBase[] WithInputs(FrameVerb verb, IReadOnlyList<SExprBase> args, IReadOnlyList<SExprBase> inputs)
    {
        var made = args.ToArray();
        if (verb.Short == "append") made[0] = new List(inputs.ToArray());
        else
            for (var i = 0; i < inputs.Count; i++) made[i] = inputs[i];
        return made;
    }

    private LazyFrameValue PlanStep(FrameVerb verb, IReadOnlyList<SExprBase> args, FrameSite site)
    {
        var given = FrameInputs(verb, args);
        var inputs = given.Select((value, i) => value switch
        {
            LazyFrameValue plan => Ungrouped(verb, plan.Plan, i),
            FrameValue frame => SourceOf(frame),
            _ => SourceOf(AsFrame(verb.Name, value, i))
        }).ToImmutableArray();
        WorkOutConstants(args);

        var step = new FrameStep
        {
            Verb = verb, Arguments = [.. WithInputs(verb, args, [.. inputs.Select(_ => NilValue.Instance)])],
            Inputs = inputs, Site = site
        };
        return new LazyFrameValue(Checked(step));
    }

    private static FramePlan Ungrouped(FrameVerb verb, FramePlan plan, int argument)
    {
        if (plan is FrameStep { Verb.Short: "group-by", Groups: var groups } && verb.Short != "agg")
            AsFrame(verb.Name, groups ?? new GroupedFrameValue(new FrameValue([], 0), [], [], 0), argument);
        return plan;
    }

    // What an expression reads of the program's variables is what they hold where the step is written. One that fails
    // here is left to be worked out, and to fail, when the plan is run, and then only if a row asks for it.
    private void WorkOutConstants(IReadOnlyList<SExprBase> args)
    {
        foreach (var argument in args)
            if (argument is FrameExpression expression) WorkOut(expression);

        void WorkOut(FrameExpression expression)
        {
            if (expression is ConstantExpression constant)
                try
                {
                    ValueOf(constant);
                }
                catch (EvalException)
                {
                    // Left for the run.
                }

            foreach (var part in expression.Parts) WorkOut(part);
        }
    }

    // The step with the columns it gives, found by doing it to frames of no rows, which checks it as it would be checked
    // there. No function of the program is called for no rows.
    private FrameStep Checked(FrameStep step)
    {
        if (step.Inputs.Any(i => i.Schema is null)) return step;
        var verb = step.Verb;
        SExprBase[] stands = [.. step.Inputs.Select(i => (SExprBase)(i is FrameStep { Groups: { } groups } ? groups : i.Schema!))];
        // Without groups, f/agg has the one group of the whole frame, even of no rows.
        if (verb.Short == "agg" && stands[0] is FrameValue whole) stands[0] = new GroupedFrameValue(whole, [], [], 0);
        var made = verb.Run(WithInputs(verb, step.Arguments, stands));
        // Which columns f/pivot-wider makes depends on the values, so only what it was given is checked.
        if (verb.Short == "pivot-wider") return step;

        var groupsOf = made as GroupedFrameValue;
        var schema = Typed(step, groupsOf?.Frame ?? (FrameValue)made);
        return step with { Schema = schema, Groups = groupsOf, FromText = StillFromText(step, schema) };
    }

    // ---- running

    // The frame, or the grouped frame, that a node gives. Only the wanted columns need be in it, all of them where null.
    private SExprBase Execute(FramePlan plan, IReadOnlySet<string>? wanted)
    {
        switch (plan)
        {
            case FrameSource source:
                return source.Frame;
            case ScanSource scan:
                return AtSite(scan.Site, () => ReadFrame("f/scan", scan.Path, scan.Options, wanted, scan.FullPath));
            case ReaderSource reader:
                return AtSite(reader.Site, () => Together([.. reader.Read(wanted, DefaultBatch)], "f/collect"));
        }

        var step = (FrameStep)plan;
        if (FiltersWhileReading(step))
        {
            var run = new Run(DefaultBatch, false, "f/collect");
            return Gather(Open(step, wanted, _ => false, run), run);
        }

        var needed = Needed(step, wanted);
        var values = step.Inputs.Select((input, i) => Execute(input, needed[i])).ToArray();
        if (step.AsWritten is { } written && !KeysOfMatchingTypes(step, values))
            return Execute(written, wanted);
        var args = WithInputs(step.Verb, step.Arguments, values);
        return AtSite(step.Site, () => step.Verb.Run(args));
    }

    // An error of a step that has no place of its own is put where the step was written, as it is for a frame.
    private static SExprBase AtSite(FrameSite site, Func<SExprBase> run)
    {
        if (!site.At.IsKnown) return run();
        EvalException failure;
        try
        {
            return run();
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            failure = e;
        }

        // Thrown out of the catch, so that it is placed here.
        var placed = PlaceIn(failure, site.Call, site.At);
        throw placed;
    }
}
