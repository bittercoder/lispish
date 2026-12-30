using System.Collections.Immutable;

namespace Lispish;

// Grouping and summarising. A summary is part of a column expression (see Evaluator.FrameExpressions.cs): in f/agg it
// gives a value for each group, and in f/with and f/where that value in each of the group's rows. The loops are in
// Frames/FrameGrouper.cs and Frames/FrameSummary.cs.
public sealed partial class Evaluator
{
    private void DefineFrameSummaries()
    {
        DefineBuiltin("%frame-group-keys", args =>
        {
            var keys = ItemsOf(args[0]);
            if (keys.Count == 0)
                throw Wrong("f/group-by takes a frame, then the columns to group by, as (f/group-by sales :region)",
                    default, "Missing columns", "no columns to group by",
                    "Name one or more after the frame.");
            return new List([.. keys.SelectMany(GroupKey)]);
        }, signature: ["keys"], doc: "The names and expressions of the keys of f/group-by.");

        DefineBuiltin("%frame-summaries", args =>
        {
            var pairs = ItemsOf(args[0]);
            if (pairs.Count == 0)
                throw Wrong("f/agg takes a frame, then a name and a summary in pairs, as :n (count)", default,
                    "Missing summaries", "nothing to summarise", "Add a name and a summary after the frame, such as :n (count).");
            for (var i = 0; i < pairs.Count; i += 2)
                if (pairs[i] is not (KeywordValue or StringValue or Symbol))
                    throw Wrong($"f/agg: expected a name for a column, but was given {pairs[i].ToSyntax()}", pairs[i].Position,
                        "Expected a column name", "this is not a name",
                        "Each summary needs a name before it, as :n (count).");
            if (pairs.Count % 2 != 0)
                throw Wrong($"f/agg takes a name and a summary in pairs, but {pairs[^1].ToSyntax()} has no summary",
                    pairs[^1].Position, "Name without a summary", "no summary follows this name",
                    $"Put a summary after it, as {pairs[^1].ToSyntax()} (sum :units), or as :n (count).");
            return new List([.. pairs.Select((item, i) => i % 2 == 0 ? item : Compiled(item, summary: true))]);
        }, signature: ["pairs"], doc: "The names and summaries of f/agg, each summary made into code.");

        DefineFrameVerb("%frame-group", "f/group-by", args => Grouped(args),
            signature: ["frame", "& keys"], doc: "A frame with its rows in groups.");
        DefineFrameVerb("%frame-agg", "f/agg", args => Aggregated(args),
            signature: ["frame", "& names-and-summaries"], doc: "A frame with a row of summaries for each group.");
        DefineBuiltin("%grouped-frame?", args => Boolean(One("f/grouped?", args) is GroupedFrameValue),
            signature: ["x"], doc: "True if x is a grouped frame.");
    }

    // A key as its name and the expression that gives it, or nil where it is the column of that name.
    private SExprBase[] GroupKey(SExprBase written)
    {
        switch (written)
        {
            case KeywordValue keyword:
                return [keyword, Make(ColumnMaker, new StringValue(keyword.Name), keyword)];
            case StringValue text:
                return [text, Make(ColumnMaker, text, text)];
            case Symbol:
                // Quoted too, to say where it was if what it holds is not a name.
                return [written, new List(new Symbol("quote"), written)];
            case List { Count: 2, First: Symbol head } column when ReadAs(head, _expandingIn ?? _global) == "col":
                return [column[1], NilValue.Instance];
            case List { Count: 2, First: KeywordValue name } computed:
                return [name, Compiled(computed[1])];
            default:
                throw Wrong(
                    "f/group-by: a computed key needs a name, written (:name expression), such as (:year (.Year :day))",
                    written.Position, "Key without a name", "this key has no name",
                    written is List ? $"Give it a name: (:name {written.ToSyntax()})"
                        : "A key is a column, such as :region, or (:name expression).");
        }
    }

    // Says that a name is taken, under the second of the two.
    private static void RequireColumnName(string function, HashSet<string> names, string name, SExprBase written)
    {
        if (!names.Add(name))
            throw Wrong($"{function}: two columns are named :{name}", written.Position,
                "Two columns of one name", $"there is already a :{name} column", "Give one of them another name.");
    }

    private GroupedFrameValue Grouped(IReadOnlyList<SExprBase> args)
    {
        const string function = "f/group-by";
        var frame = AsFrame(function, args[0]);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var columns = new System.Collections.Generic.List<FrameColumn>();
        for (var i = 1; i + 1 < args.Count; i += 2)
        {
            if (args[i] is not (KeywordValue or StringValue))
                throw Wrong($"{function}: a column name is a keyword or a string, but was given {args[i].ToSyntax()}",
                    args[i + 1].Position, "Expected a column name",
                    $"this holds {Blame.Describe(args[i])}", "Give a column name, such as :region.");
            var name = SpelledName(args[i])!;
            RequireColumnName(function, names, name, args[i]);
            var expression = args[i + 1] as FrameExpression ?? new ColumnExpression(name, args[i]);
            columns.Add(ValuesOf(function, frame, expression).Named(name));
        }

        var grouper = new FrameGrouper(columns.Count);
        var first = new System.Collections.Generic.List<int>(); // the first row of each group
        var ids = grouper.Add(columns, frame.Height, first);
        var rows = first.ToArray();
        return new GroupedFrameValue(frame, [.. columns.Select(c => c.Take(rows))], ids, grouper.Count);
    }

    private FrameValue Aggregated(IReadOnlyList<SExprBase> args)
    {
        const string function = "f/agg";
        var grouped = args[0] as GroupedFrameValue;
        var frame = grouped?.Frame ?? args[0] as FrameValue ?? throw NotAFrame(function, args[0], 0,
            "a frame or a grouped frame", "Give it a frame, or what f/group-by returns.");
        var group = grouped is null ? Grouping.Whole : new Grouping(grouped.Ids, grouped.Count);

        var columns = grouped?.KeyColumns.ToBuilder() ?? ImmutableArray.CreateBuilder<FrameColumn>();
        var names = new HashSet<string>(columns.Select(c => c.Name), StringComparer.Ordinal);
        for (var i = 1; i + 1 < args.Count; i += 2)
        {
            var name = ColumnName(function, args[i], Spot.Arg(i));
            RequireColumnName(function, names, name, args[i]);
            columns.Add(ValuesOf(function, frame, args[i + 1], group, perGroup: true).Named(name));
        }

        return new FrameValue(columns.ToImmutable(), group.Count);
    }

    // Whether an expression has a value in each row, as one that names a column outside a summary does. A function that
    // is given a whole group's values gives one value for the group.
    private bool IsRowLevel(FrameExpression expression, Rows rows) => expression switch
    {
        ColumnExpression => true,
        SummaryExpression => false,
        CallExpression { Member: false } call when OperatorOf(call) is null => false,
        LocalExpression local => !rows.Locals.ContainsKey(local.Name),
        _ => expression.Parts.Any(part => IsRowLevel(part, rows))
    };

    private static bool UsesLocals(FrameExpression expression) =>
        expression is LocalExpression || expression.Parts.Any(UsesLocals);

    // Every row, with what the lets around bind them to, to work out what is summarised.
    private Rows Every(Rows rows, IEnumerable<FrameExpression> expressions)
    {
        var every = new Rows(rows.Verb, rows.Frame, rows.Group, false);
        if (!expressions.Any(UsesLocals)) return every;
        foreach (var (name, value) in rows.Lets)
            every = every with
            {
                Locals = every.Locals.SetItem(name, Work(value, every)),
                Lets = every.Lets.Add((name, value))
            };
        return every;
    }

    private FrameSummariser NewSummariser(SummaryExpression summary, FrameColumn? values)
    {
        var name = summary.Kind.ToString().ToLowerInvariant();
        return FrameSummariser.For(summary.Kind, values,
            summary.Argument is ColumnExpression column ? ":" + column.Name : "the expression", Add,
            value => IsNumber(value)
                ? ToDouble(value)
                : throw new EvalException($"{name} needs numbers, but got {value.ToSyntax()}", default),
            (a, b) => CompareValues(a, b));
    }

    // Runs a part of the work of a summary, saying of any failure what the summary is and where it was written.
    private static T Summarising<T>(SummaryExpression summary, string verb, FrameColumn? values, Func<T> work)
    {
        T result;
        Exception? failure = null;
        try
        {
            result = work();
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            (failure, result) = (e, default!);
        }
        catch (OverflowException e)
        {
            (failure, result) = (e, default!);
        }
        if (failure is OverflowException) throw Overflowed(summary.Written.Position, failure);
        if (failure is EvalException broke)
        {
            var written = summary.Written as List;
            var at = written is { Count: > 1 } && written[1].Position.IsKnown ? written[1].Position : summary.Written.Position;
            var of = written is { Count: > 1 } ? written[1].ToSyntax() : "it";
            var numeric = values is null || values.Type.IsNumeric();
            var message = broke.Detail.StartsWith(verb, StringComparison.Ordinal) ? broke.Detail : $"{verb}: {broke.Detail}";
            if (summary.Kind is FrameSummaryKind.Min or FrameSummaryKind.Max)
                throw Wrong(message.Replace("f/sort-by: ", ""), at, "Values that cannot be compared", "not all of these can be compared",
                    $"Make them one type first with f/with, or use (first {of}) or (n-distinct {of}).", broke.InnerException);
            throw new EvalException(message, at, broke.InnerException)
            {
                InExpansion = true,
                Details = Says("Type mismatch",
                    numeric || values!.Type == FrameType.Any ? "not all of this is numbers"
                        : $"this is a {values.Type.Name()} column",
                    $"To count the values, use (count {of}) or (n-distinct {of}).") with { Text = message }
            };
        }

        return result;
    }

    private FrameColumn WorkSummary(SummaryExpression summary, Rows rows)
    {
        var argument = summary.Argument;
        var values = argument is null ? null : Work(argument, Every(rows, [argument]));
        var (frame, group) = (rows.Frame, rows.Group);
        var ids = group.Ids ?? new int[frame.Height];

        var result = Summarising(summary, rows.Verb, values, () =>
        {
            var summariser = NewSummariser(summary, values);
            summariser.Add(values, ids, group.Count);
            return summariser.Finish(group.Count);
        });

        if (rows.PerGroup) return rows.Selected is null ? result : result.Take(rows.Selected);
        return result.Take(rows.Selected is null ? ids : [.. rows.Selected.Select(row => ids[row])]);
    }

    // The rows of each group, in order: those of group g are from Starts[g] to Starts[g + 1] of Rows.
    private readonly record struct GroupMembers(int[] Starts, int[] Rows)
    {
        public ReadOnlyMemory<int> Of(int group) => Rows.AsMemory(Starts[group], Starts[group + 1] - Starts[group]);
    }

    private static GroupMembers Members(int[] ids, int count)
    {
        var starts = new int[count + 1];
        foreach (var id in ids) starts[id + 1]++;
        for (var g = 0; g < count; g++) starts[g + 1] += starts[g];
        var rows = new int[ids.Length];
        var next = starts[..];
        for (var row = 0; row < ids.Length; row++) rows[next[ids[row]]++] = row;
        return new GroupMembers(starts, rows);
    }

    private static VectorValue VectorOf(FrameColumn column, ReadOnlyMemory<int> rows)
    {
        var values = new SExprBase[rows.Length];
        for (var i = 0; i < values.Length; i++) values[i] = column[rows.Span[i]];
        return VectorValue.Of(values);
    }

    // A function given the values that each group has, in a vector for each argument that has one in every row.
    private FrameColumn PerGroup(CallExpression call, Rows rows)
    {
        RequireFunction(call);

        var every = Every(rows, call.Arguments);
        var rowLevel = call.Arguments.Select(a => IsRowLevel(a, rows)).ToArray();
        var args = call.Arguments.Select((a, i) => Work(a, rowLevel[i] ? every : rows)).ToArray();

        var members = Members(rows.Group.Ids ?? new int[rows.Frame.Height], rows.Group.Count);

        var values = new SExprBase[rows.Count];
        for (var i = 0; i < values.Length; i++)
        {
            var g = rows.Selected?[i] ?? i;
            var given = new SExprBase[args.Length];
            for (var a = 0; a < args.Length; a++)
                given[a] = rowLevel[a] ? VectorOf(args[a], members.Of(g)) : args[a][i];
            values[i] = Invoke(call.Function, given, call.Written.Position, call.Written as List);
        }

        return FrameColumn.Of("", values);
    }
}
