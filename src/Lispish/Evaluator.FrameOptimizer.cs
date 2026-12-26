using System.Collections.Immutable;

namespace Lispish;

// What is done to a lazy plan before it is run, to read and keep less, and what f/explain says of it. None of it may
// change what the plan gives, or whether it fails:
//
// - A column is left unread only where no step can see it.
// - A filter runs sooner only past a step that neither adds, drops nor reorders what the filter is true of. Past one
//   that does no more than name columns, any filter may go. Past one that could fail, or whose column's type depends on
//   the rows it is given, only a filter that can be given any rows goes, and only where the step cannot fail either.
public sealed partial class Evaluator
{
    // ---- what a step reads

    // The columns an expression reads, or null where it may read any of them.
    private IReadOnlySet<string>? Reads(SExprBase argument) => argument switch
    {
        DescendingExpression descending => Reads(descending.Key),
        ConstantExpression { Value: null } => null,
        FrameExpression expression => ColumnsRead(expression),
        _ => null
    };

    // The columns that each input has to have, for the step to give the wanted ones. Null is all of them.
    private IReadOnlySet<string>?[] Needed(FrameStep step, IReadOnlySet<string>? wanted)
    {
        var all = new IReadOnlySet<string>?[step.Inputs.Length];
        if (step.Inputs.Any(i => i.Schema is null)) return all;
        var args = step.Arguments;
        var verb = step.Verb.Short;
        if (verb == "join") return NeededOfJoin(step, wanted);

        // Some steps take no account of what is wanted of them, as they give what they name.
        var names = verb is "select" or "agg" ? new HashSet<string>(StringComparer.Ordinal)
            : wanted is null ? null : new HashSet<string>(wanted, StringComparer.Ordinal);

        void Add(IEnumerable<string>? more)
        {
            if (more is null) names = null;
            else names?.UnionWith(more);
        }

        switch (verb)
        {
            case "where":
                Add(Reads(args[1]));
                break;
            case "with" or "agg":
                for (var i = 2; i < args.Length; i += 2) Add(Reads(args[i]));
                break;
            case "group-by":
                for (var i = 1; i + 1 < args.Length; i += 2)
                    Add(args[i + 1] is FrameExpression key ? Reads(key) : [SpelledName(args[i])!]);
                break;
            case "sort-by":
                foreach (var key in args.Skip(1)) Add(Reads(key));
                break;
            case "select" or "drop":
                Add(ItemsOf(args[1]).Select(n => SpelledName(n)!));
                break;
            case "rename":
                var renamed = ItemsOf(args[1]);
                if (names is not null)
                    for (var i = 0; i + 1 < renamed.Count; i += 2)
                        if (names.Remove(SpelledName(renamed[i + 1])!)) names.Add(SpelledName(renamed[i])!);
                Add(renamed.Where((_, i) => i % 2 == 0).Select(n => SpelledName(n)!));
                break;
            case "distinct" or "drop-missing":
                var named = ItemsOf(args[1]);
                Add(named.Count == 0 ? null : named.Select(n => SpelledName(n)!));
                break;
            case "fill-missing":
                Add(ItemsOf(args[1]).Where((_, i) => i % 2 == 0).Select(n => SpelledName(n)!));
                break;
            case "pivot-longer":
                Add(ItemsOf(args[1]).Select(n => SpelledName(n)!));
                break;
            case "head" or "tail" or "append":
                break;
            default:
                names = null; // f/describe and f/pivot-wider see every column
                break;
        }

        for (var i = 0; i < all.Length; i++) all[i] = names is null ? null : Among(step.Inputs[i], names);
        return all;
    }

    private static IReadOnlySet<string> Among(FramePlan input, IEnumerable<string> names) =>
        names.Where(n => input.Schema!.Column(n) is not null).ToHashSet(StringComparer.Ordinal);

    private sealed record JoinShape(string How, string Suffix, List<(string Left, string Right)> Keys);

    // What a join that has been checked matches.
    private static JoinShape ShapeOfJoin(FrameStep step)
    {
        var options = Options("f/join", step.Arguments[2], 2, "on", "how", "suffix");
        var keys = options["on"].Value switch
        {
            MapValue map => map.Items.Select(e => (SpelledName(e.Key)!, SpelledName(e.Value)!)).ToList(),
            VectorValue vector => vector.Items.Select(n => (SpelledName(n)!, SpelledName(n)!)).ToList(),
            var name => [(SpelledName(name)!, SpelledName(name)!)]
        };
        return new JoinShape(
            options.TryGetValue("how", out var how) ? SpelledName(how.Value)! : "inner",
            options.TryGetValue("suffix", out var suffix) ? SpelledName(suffix.Value)! : "-right", keys);
    }

    private static IReadOnlySet<string>?[] NeededOfJoin(FrameStep step, IReadOnlySet<string>? wanted)
    {
        if (wanted is null) return [null, null];
        var (how, suffix, keys) = ShapeOfJoin(step);
        var (left, right) = (step.Inputs[0].Schema!, step.Inputs[1].Schema!);
        var rightKeys = keys.Select(k => k.Right).ToHashSet(StringComparer.Ordinal);
        var taken = how is "semi" or "anti"
            ? []
            : right.Columns.Select(c => c.Name)
                .Where(n => !rightKeys.Contains(n) && wanted.Contains(left.Column(n) is null ? n : n + suffix)).ToList();
        // A column of the right has the ending only where the left has its name, so that one is kept with it.
        return
        [
            Among(step.Inputs[0], keys.Select(k => k.Left).Concat(wanted).Concat(taken)),
            Among(step.Inputs[1], rightKeys.Concat(taken))
        ];
    }

    // ---- types

    // The type of the column that an expression gives, which is any where it cannot be told before it is run.
    private FrameType TypeOf(FrameExpression expression, FrameValue schema,
        ImmutableDictionary<string, FrameType>? locals = null)
    {
        locals ??= ImmutableDictionary<string, FrameType>.Empty;
        FrameType Of(FrameExpression part) => TypeOf(part, schema, locals);
        switch (expression)
        {
            case ColumnExpression column:
                return schema.Column(column.Name)?.Type ?? FrameType.Any;
            case ConstantExpression constant:
                return constant.Value switch
                {
                    IntValue => FrameType.Int,
                    DoubleValue => FrameType.Double,
                    DecimalValue => FrameType.Decimal,
                    StringValue => FrameType.String,
                    BooleanValue => FrameType.Bool,
                    _ => FrameType.Any
                };
            case LocalExpression local:
                return locals.GetValueOrDefault(local.Name, FrameType.Any);
            case LetExpression let:
                return TypeOf(let.Body, schema, locals.SetItem(let.Name, Of(let.Value)));
            case IfExpression branch:
                var then = Of(branch.Then);
                return then == Of(branch.Else) ? then : FrameType.Any;
            case LogicalExpression logical:
                return logical.Arguments.All(a => Of(a) == FrameType.Bool) ? FrameType.Bool : FrameType.Any;
            case DescendingExpression descending:
                return Of(descending.Key);
            case SummaryExpression summary:
                return SummaryType(summary.Kind, summary.Argument is null ? FrameType.Any : Of(summary.Argument));
            case CallExpression call:
                return OperatorOf(call)?.ResultType([.. call.Arguments.Select(Of)]) ?? FrameType.Any;
            default:
                return FrameType.Any;
        }
    }

    private static FrameType SummaryType(FrameSummaryKind kind, FrameType argument) => kind switch
    {
        FrameSummaryKind.Count or FrameSummaryKind.NDistinct => FrameType.Int,
        FrameSummaryKind.Min or FrameSummaryKind.Max or FrameSummaryKind.First or FrameSummaryKind.Last => argument,
        // A sum of ints that does not fit one is a larger number, in a column of any.
        FrameSummaryKind.Sum => argument is FrameType.Double or FrameType.Decimal ? argument : FrameType.Any,
        _ => argument switch
        {
            FrameType.Int or FrameType.Double => FrameType.Double,
            FrameType.Decimal => FrameType.Decimal,
            _ => FrameType.Any
        }
    };

    // Whether an expression gives a value for any row at all, calls nothing of the program's, and reads one row at a time.
    private bool CannotFail(FrameExpression expression, FrameValue schema,
        ImmutableDictionary<string, FrameType>? locals = null)
    {
        locals ??= ImmutableDictionary<string, FrameType>.Empty;
        bool Safe(FrameExpression part) => CannotFail(part, schema, locals);
        return expression switch
        {
            ColumnExpression or LocalExpression => true,
            ConstantExpression constant => constant.Value is { } value && !DotNet.IsFunction(value),
            LetExpression let => Safe(let.Value)
                && CannotFail(let.Body, schema, locals.SetItem(let.Name, TypeOf(let.Value, schema, locals))),
            IfExpression or LogicalExpression => expression.Parts.All(Safe),
            CallExpression call => OperatorOf(call) is { } known && call.Arguments.All(Safe)
                && known.CannotFail([.. call.Arguments.Select(a => TypeOf(a, schema, locals))]),
            _ => false
        };
    }

    // Whether an expression cannot fail, and gives a column of the same type whichever rows it is given.
    private bool KeepsItsType(FrameExpression expression, FrameValue schema) => expression switch
    {
        ColumnExpression => true,
        ConstantExpression { Delayed: false, Value: IntValue or DoubleValue or DecimalValue or StringValue or BooleanValue } =>
            true,
        CallExpression call => OperatorOf(call) is { } known && call.Arguments.All(a => KeepsItsType(a, schema))
            && known.KeepsItsType([.. call.Arguments.Select(a => TypeOf(a, schema))]),
        _ => false
    };

    // The columns after one that f/with makes is added to them, or takes the place of one of its name.
    private FrameValue WithColumn(FrameValue schema, string name, FrameExpression made)
    {
        var column = NoCells(name, TypeOf(made, schema));
        var at = schema.IndexOf(name);
        return new FrameValue(at >= 0 ? schema.Columns.SetItem(at, column) : schema.Columns.Add(column), 0);
    }

    // The columns of a step, with the types of those that an expression or a filling makes.
    private FrameValue Typed(FrameStep step, FrameValue made)
    {
        var args = step.Arguments;
        var input = step.Inputs[0].Schema!;
        var columns = made.Columns;
        void Set(string name, FrameType type) => columns = columns.SetItem(made.IndexOf(name), NoCells(name, type));

        if (step.Is("with"))
        {
            var sofar = input;
            for (var i = 1; i + 1 < args.Length; i += 2)
            {
                sofar = WithColumn(sofar, SpelledName(args[i])!, (FrameExpression)args[i + 1]);
            }

            return sofar;
        }

        if (step.Is("agg"))
            for (var i = 1; i + 1 < args.Length; i += 2)
                Set(SpelledName(args[i])!, TypeOf((FrameExpression)args[i + 1], input));
        if (step.Is("fill-missing"))
            foreach (var name in ItemsOf(args[1]).Where((_, i) => i % 2 == 0))
                Set(SpelledName(name)!, FrameType.Any);
        return new FrameValue(columns, 0);
    }

    private ImmutableHashSet<string> StillFromText(FrameStep step, FrameValue schema)
    {
        var args = step.Arguments;
        var names = step.Inputs[0].FromText;
        switch (step.Verb.Short)
        {
            case "where" or "select" or "drop" or "sort-by" or "head" or "tail" or "distinct" or "drop-missing" or "join":
                break;
            case "with":
                names = names.Except(args.Skip(1).Where((_, i) => i % 2 == 0).Select(n => SpelledName(n)!));
                break;
            case "fill-missing":
                names = names.Except(ItemsOf(args[1]).Where((_, i) => i % 2 == 0).Select(n => SpelledName(n)!));
                break;
            case "rename":
                var pairs = ItemsOf(args[1]);
                var renamed = new List<string>();
                for (var i = 0; i + 1 < pairs.Count; i += 2)
                    if (names.Contains(SpelledName(pairs[i])!)) renamed.Add(SpelledName(pairs[i + 1])!);
                names = names.Except(pairs.Where((_, i) => i % 2 == 0).Select(n => SpelledName(n)!)).Union(renamed);
                break;
            default:
                return ImmutableHashSet<string>.Empty;
        }

        return names.Where(n => schema.Column(n) is not null).ToImmutableHashSet(StringComparer.Ordinal);
    }

    // ---- moving filters earlier

    private FramePlan Optimize(FramePlan plan)
    {
        if (plan is not FrameStep step) return plan;
        step = step with { Inputs = [.. step.Inputs.Select(Optimize)] };
        return step.Is("where") ? MoveFilter(step) : step;
    }

    // A filter as near to where its rows are read as it can go.
    private FrameStep MoveFilter(FrameStep filter)
    {
        if (filter.Inputs[0] is not FrameStep below || Past(filter, below) is not var (side, test)) return filter;
        var input = below.Inputs[side];
        var moved = filter with
        {
            Arguments = filter.Arguments.SetItem(1, test), Inputs = [input], Schema = input.Schema,
            FromText = input.FromText, MovedPast = filter.MovedPast.Add(below.Verb.Short)
        };
        return below with
        {
            Inputs = below.Inputs.SetItem(side, MoveFilter(moved)),
            AsWritten = below.Is("join") ? filter : below.AsWritten
        };
    }

    // Which input of the step below a filter can be run on instead, and the test it is there, or null if it cannot.
    private (int Side, FrameExpression Test)? Past(FrameStep filter, FrameStep below)
    {
        if (below.Inputs.Any(i => i.Schema is null)) return null;
        var test = (FrameExpression)filter.Arguments[1];
        // A function of a row sees every column, and so what the step below does to them.
        if (Reads(test) is not { } reads) return null;
        var input = below.Inputs[0];
        var args = below.Arguments;
        switch (below.Verb.Short)
        {
            case "select" or "drop":
                return (0, test);
            case "rename":
                // What a summary says is wrong names its column, which has to be the name the program used.
                if (HasSummary(test)) return null;
                var pairs = ItemsOf(args[1]);
                var old = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var i = 0; i + 1 < pairs.Count; i += 2) old[SpelledName(pairs[i + 1])!] = SpelledName(pairs[i])!;
                return (0, WithColumnsNamed(test, old));
            case "sort-by":
                return CannotFail(test, input.Schema!) && args.Skip(1).All(k => CanBeOrdered((FrameExpression)k, input))
                    ? (0, test)
                    : null;
            case "with":
                if (!CannotFail(test, input.Schema!)) return null;
                var sofar = input.Schema!;
                for (var i = 1; i + 1 < args.Length; i += 2)
                {
                    var name = SpelledName(args[i])!;
                    var made = (FrameExpression)args[i + 1];
                    if (reads.Contains(name) || !KeepsItsType(made, sofar)) return null;
                    sofar = WithColumn(sofar, name, made);
                }

                return (0, test);
            case "join":
                var (how, _, keys) = ShapeOfJoin(below);
                var (left, right) = (below.Inputs[0].Schema!, below.Inputs[1].Schema!);
                if (how is "inner" or "left" or "semi" or "anti" && reads.All(n => left.Column(n) is not null))
                    return CannotFail(test, left) ? (0, test) : null;
                return how == "inner"
                       && reads.All(n => left.Column(n) is null && right.Column(n) is not null && keys.All(k => k.Right != n))
                       && CannotFail(test, right)
                    ? (1, test)
                    : null;
            default:
                return null;
        }
    }

    private static bool HasSummary(FrameExpression expression) =>
        expression is SummaryExpression || expression.Parts.Any(HasSummary);

    private bool CanBeOrdered(FrameExpression key, FramePlan input) => key switch
    {
        DescendingExpression descending => CanBeOrdered(descending.Key, input),
        ColumnExpression column => input.FromText.Contains(column.Name)
            || input.Schema!.Column(column.Name) is { Type: not FrameType.Any },
        _ => CannotFail(key, input.Schema!) && TypeOf(key, input.Schema!) != FrameType.Any
    };

    private static FrameExpression WithColumnsNamed(FrameExpression expression, Dictionary<string, string> names)
    {
        FrameExpression In(FrameExpression part) => WithColumnsNamed(part, names);
        return expression switch
        {
            ColumnExpression column when names.TryGetValue(column.Name, out var other) => column with { Name = other },
            CallExpression call => call with { Arguments = [.. call.Arguments.Select(In)] },
            IfExpression branch => new IfExpression(In(branch.Test), In(branch.Then), In(branch.Else)),
            LogicalExpression logical => logical with { Arguments = [.. logical.Arguments.Select(In)] },
            LetExpression let => new LetExpression(let.Name, In(let.Value), In(let.Body)),
            _ => expression
        };
    }

    // Whether each pair of keys is of types that match whatever their cells are. Where they are not, a join that filters
    // were moved into might find a side empty and match what it would have refused.
    private static bool KeysOfMatchingTypes(FrameStep join, SExprBase[] values)
    {
        var (left, right) = ((FrameValue)values[0], (FrameValue)values[1]);
        return ShapeOfJoin(join).Keys.All(k =>
        {
            var (a, b) = (left.Column(k.Left)!.Type, right.Column(k.Right)!.Type);
            return a == b || a == FrameType.Any || b == FrameType.Any || a.IsNumeric() && b.IsNumeric();
        });
    }

    // ---- explaining

    private string Explained(FramePlan plan)
    {
        var lines = new System.Collections.Generic.List<string>();
        Explain(plan, null, "", false, lines);
        return string.Join('\n', lines);
    }

    // Each step that keeps more than a batch of rows says what it keeps. The others work a batch at a time in f/sink.
    private void Explain(FramePlan plan, IReadOnlySet<string>? wanted, string indent, bool summarised,
        System.Collections.Generic.List<string> lines)
    {
        switch (plan)
        {
            case FrameSource { Frame: var frame }:
                lines.Add($"{indent}frame of {Suggest.Plural(frame.Height, "row")}: {ColumnList(frame)}");
                return;
            case ReaderSource reader:
                var columns = "";
                if (wanted is not null && reader.Schema!.Columns.Count(c => wanted.Contains(c.Name)) is var count
                    && count < reader.Schema.Width)
                    columns = $", reading {count} of {reader.Schema.Width} columns" + (count > 0
                        ? ": " + string.Join(' ', reader.Schema.Columns.Where(c => wanted.Contains(c.Name)).Select(c => ":" + c.Name))
                        : "");
                lines.Add($"{indent}scan {reader.Format} {new StringValue(reader.Path).ToSyntax()}{columns}");
                return;
            case ScanSource scan:
                var reading = "";
                // Only separated values can be read a column at a time.
                if (scan.Schema is { } schema && wanted is not null && wanted.Count < schema.Width)
                {
                    var read = schema.Columns.Where(c => wanted.Contains(c.Name)).Select(c => ":" + c.Name).ToList();
                    reading = $", reading {read.Count} of {schema.Width} columns"
                        + (read.Count > 0 ? ": " + string.Join(' ', read) : "");
                }

                if (scan.Schema is null) reading += "  ; read whole";
                lines.Add($"{indent}scan {new StringValue(scan.Path).ToSyntax()}{reading}");
                return;
        }

        var step = (FrameStep)plan;
        var needed = Needed(step, wanted);
        var flow = Flow(step);
        Explain(step.Inputs[0], needed[0], indent, flow == FrameFlow.Summaries, lines);
        var notes = new System.Collections.Generic.List<string>();
        if (step.MovedPast.Length > 0) notes.Add($"moved before {Suggest.Join([.. step.MovedPast], "and")}");
        // The groups of a summary that is worked out a batch at a time are made as part of it.
        if (!(summarised && step.Is("group-by")) && Holding(step, flow) is { } held) notes.Add(held);
        lines.Add(indent + DescribeStep(step) + (notes.Count > 0 ? "  ; " + string.Join("; ", notes) : ""));
        for (var i = 1; i < step.Inputs.Length; i++) Explain(step.Inputs[i], needed[i], indent + "  ", false, lines);
    }

    private string DescribeStep(FrameStep step)
    {
        var args = step.Arguments;
        var verb = step.Verb.Short;
        IEnumerable<string> Each(SExprBase items) => ItemsOf(items).Select(i => i.ToSyntax());

        IEnumerable<string> said = verb switch
        {
            "where" => [Source((FrameExpression)args[1])],
            "with" or "agg" => Enumerable.Range(0, (args.Length - 1) / 2)
                .Select(i => $"{args[1 + 2 * i].ToSyntax()} {Source((FrameExpression)args[2 + 2 * i])}"),
            "group-by" => Enumerable.Range(0, (args.Length - 1) / 2).Select(i =>
                args[2 + 2 * i] is FrameExpression key && !(key is ColumnExpression c && c.Name == SpelledName(args[1 + 2 * i]))
                    ? $"({args[1 + 2 * i].ToSyntax()} {Source(key)})"
                    : args[1 + 2 * i].ToSyntax()),
            "sort-by" => args.Skip(1).Select(k => Source((FrameExpression)k)),
            "join" => Each(args[2]),
            "append" or "describe" => [],
            "pivot-longer" => Each(args[2]).Prepend(args[1].ToSyntax()),
            _ => Each(args[1])
        };
        return string.Join(' ', said.Prepend(verb));
    }

    private string Source(FrameExpression expression)
    {
        string Form(string head, IEnumerable<FrameExpression> parts) => $"({string.Join(' ', parts.Select(Source).Prepend(head))})";
        return expression switch
        {
            ColumnExpression column => column.Name.Any(c => char.IsWhiteSpace(c) || c is '(' or ')' or '"')
                ? $"(col {new StringValue(column.Name).ToSyntax()})"
                : ":" + column.Name,
            ConstantExpression constant => constant.Written.ToSyntax(),
            // Written again from its parts, as a column may have another name where the call now is.
            CallExpression { Written: List written } call when OperatorOf(call) is not null
                && written.Count == call.Arguments.Length + 1 => Form(written.First.ToSyntax(), call.Arguments),
            CallExpression call => call.Written.ToSyntax(),
            SummaryExpression summary => summary.Written.ToSyntax(),
            IfExpression branch => Form("if", branch.Parts),
            LogicalExpression logical => Form(logical.Or ? "or" : "and", logical.Arguments),
            DescendingExpression descending => Form("desc", [descending.Key]),
            LetExpression let => $"(let ({let.Name} {Source(let.Value)}) {Source(let.Body)})",
            LocalExpression local => local.Name,
            _ => expression.ToSyntax()
        };
    }
}
