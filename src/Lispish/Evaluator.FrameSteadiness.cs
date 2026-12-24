using System.Collections.Immutable;

namespace Lispish;

// Whether a step of a plan can be done a batch at a time and give what it gives when done to all of the rows at once.
// A column that an expression makes is typed by its values. Where those could be ints in one batch and doubles in the
// next, what reads them would see something else than it does of a whole column, which is of doubles. So the types that
// an expression can give are worked out before it is run, from the types of the columns it reads, which are the same in
// every batch.
public sealed partial class Evaluator
{
    // The types that a value can be of: none where it is always missing, and null where it cannot be told before it is
    // run. Reliable is false where the values themselves, and not only their type, can depend on the rows in the batch,
    // as the text of a number does.
    private sealed record Forecast(ImmutableHashSet<(FrameType Type, bool Days)>? Kinds, bool Reliable = true)
    {
        public static readonly Forecast Unknown = new((ImmutableHashSet<(FrameType, bool)>?)null);
        public static readonly Forecast Unreliable = new(null, false);
        public static readonly Forecast Nothing = new(ImmutableHashSet<(FrameType, bool)>.Empty);

        public static Forecast Of(FrameType type, bool days = false, bool reliable = true) =>
            new(ImmutableHashSet.Create((type, days)), reliable);

        /// <summary>Whether it is of one type whichever rows are read.</summary>
        public bool Steady => Reliable && Kinds is { Count: <= 1 };

        /// <summary>
        /// Whether batches of different types could not be put right in what has been written of them: ints among
        /// doubles and days among times can, as each is written as the other.
        /// </summary>
        public bool Mixes => Kinds is { Count: > 1 } kinds
                             && !kinds.All(k => k.Type is FrameType.Int or FrameType.Double)
                             && !kinds.All(k => k.Type == FrameType.Date);

        public Forecast Or(Forecast other) => new(
            Kinds is null || other.Kinds is null ? null : Kinds.Union(other.Kinds), Reliable && other.Reliable);

        public static Forecast OfColumn(FrameColumn column) => Of(column.Type, IsDays(column));
    }

    private Forecast Predict(FrameExpression expression, Func<string, Forecast> column,
        ImmutableDictionary<string, Forecast>? locals = null)
    {
        locals ??= ImmutableDictionary<string, Forecast>.Empty;
        Forecast Part(FrameExpression part) => Predict(part, column, locals);
        switch (expression)
        {
            case ColumnExpression read:
                return column(read.Name);
            case ConstantExpression constant:
                try
                {
                    var value = ValueOf(constant);
                    if (IsFunction(value)) return Forecast.Unknown;
                    return value is NilValue
                        ? Forecast.Nothing
                        : Forecast.OfColumn(FrameColumn.Of("", [value]));
                }
                catch (EvalException)
                {
                    // Said when the step is run.
                    return Forecast.Unknown;
                }

            case LocalExpression local:
                return locals.GetValueOrDefault(local.Name, Forecast.Unknown);
            case LetExpression let:
                return Predict(let.Body, column, locals.SetItem(let.Name, Part(let.Value)));
            case IfExpression branch:
                var either = Part(branch.Then).Or(Part(branch.Else));
                return either with { Reliable = either.Reliable && Part(branch.Test).Reliable };
            case LogicalExpression logical:
                return logical.Arguments.Select(Part).Aggregate(Forecast.Nothing, (a, b) => a.Or(b));
            case CallExpression call:
                return PredictCall(call, [.. call.Arguments.Select(Part)]);
            default:
                return Forecast.Unreliable;
        }
    }

    private Forecast PredictCall(CallExpression call, Forecast[] args)
    {
        var reliable = args.All(a => a.Reliable);
        var core = OperatorOf(call);
        // Comparing numbers, and making a number into one of a type, take no notice of whether it was an int or a double.
        if (core is not null)
        {
            var result = core switch
            {
                { Comparison: not null } or { Name: "not" or "zero?" or "pos?" or "neg?" or "even?" or "odd?" } =>
                    Forecast.Of(FrameType.Bool),
                { Name: "double" or "float" } => Forecast.Of(FrameType.Double),
                { Name: "decimal" } => Forecast.Of(FrameType.Decimal),
                { Name: "int" } => Forecast.Of(FrameType.Int),
                _ => null
            };
            if (result is not null)
                // Days and times are not the same to a comparison, though.
                return result with { Reliable = reliable && !args.Any(a => a.Kinds is { } k && k.Count(t => t.Type == FrameType.Date) > 1) };
        }

        // Anything else can give another value for a double than for the int it was.
        if (!args.All(a => a.Steady)) return Forecast.Unreliable;
        if (core is null)
            return call.Written is List { First: Symbol { Name: "str" } } && IsCore("str", call.Function)
                ? Forecast.Of(FrameType.String)
                : Forecast.Unknown;
        if (args.Any(a => a.Kinds!.IsEmpty)) return Forecast.Nothing;
        var types = args.Select(a => a.Kinds!.First().Type).ToHashSet();
        if (!types.All(t => t.IsNumeric())) return Forecast.Unknown;
        if (core.Arithmetic is { } arithmetic)
        {
            var doubles = types.Contains(FrameType.Double);
            var decimals = types.Contains(FrameType.Decimal);
            if (doubles) return decimals ? Forecast.Unknown : Forecast.Of(FrameType.Double);
            if (decimals) return Forecast.Of(FrameType.Decimal);
            // Ints that do not fit one are larger numbers in a column of any, which holds the same values.
            return Forecast.Of(arithmetic == FrameArithmetic.Divide ? FrameType.Double : FrameType.Int);
        }

        // min and max give one of what they are given, so of two types they give either.
        return types.Count == 1 ? Forecast.Of(types.First()) : Forecast.Unknown;
    }

    private bool IsCore(string name, SExprBase function) =>
        _global.OwnCell(name) is { Core: true } cell && ReferenceEquals(cell.Value, function);

    // Whether a step that works a batch at a time has to be done to all of the rows at once instead, as the first batch
    // with rows shows the types of the columns it reads. `read` says whether what follows reads a column.
    private bool NeedsEveryRow(FrameStep step, FrameValue first, Func<string, bool> read)
    {
        var args = step.Arguments;
        var made = new Dictionary<string, Forecast>(StringComparer.Ordinal);
        Forecast Column(string name) => made.TryGetValue(name, out var forecast) ? forecast
            : first.Column(name) is { } column ? Forecast.OfColumn(column)
            : Forecast.Unknown;

        bool Unfit(string name, Forecast forecast, bool isRead) =>
            !forecast.Reliable || forecast.Mixes || isRead && !forecast.Steady;

        switch (step.Verb.Short)
        {
            case "where":
                return !Predict((FrameExpression)args[1], Column).Reliable;
            case "with":
                var expressions = args.Where((_, i) => i > 0 && i % 2 == 0).ToArray();
                for (var i = 1; i + 1 < args.Length; i += 2)
                {
                    var name = SpelledName(args[i])!;
                    var forecast = Predict((FrameExpression)args[i + 1], Column);
                    // A later name of the same f/with can read an earlier one, as a later step can.
                    var isRead = read(name)
                        || expressions.Skip((i + 1) / 2).Any(e => Reads(e) is not { } reads || reads.Contains(name));
                    if (Unfit(name, forecast, isRead)) return true;
                    made[name] = forecast;
                }

                return false;
            case "fill-missing":
                var pairs = ItemsOf(args[1]);
                for (var i = 0; i + 1 < pairs.Count; i += 2)
                {
                    var name = SpelledName(pairs[i])!;
                    var held = Column(name);
                    var type = held.Kinds is { Count: 1 } ? held.Kinds.First().Type : FrameType.Any;
                    var fill = pairs[i + 1] is NilValue ? Forecast.Nothing
                        : Forecast.OfColumn(FrameColumn.Of("", [pairs[i + 1]]));
                    var forecast = type == FrameType.Any ? Forecast.Unknown
                        : type is FrameType.Double or FrameType.Decimal && fill.Kinds!.All(k => k.Type == FrameType.Int) ? held
                        : held.Or(fill);
                    if (Unfit(name, forecast, read(name))) return true;
                }

                return false;
            // The columns are put end to end, and one with no values in a batch does not say what type the whole is.
            case "pivot-longer":
                var turned = ItemsOf(args[1]).Select(n => Column(SpelledName(n)!)).Aggregate(Forecast.Nothing, (a, b) => a.Or(b));
                var options = Options("f/pivot-longer", args[2], 2, "names-to", "values-to");
                var values = options.TryGetValue("values-to", out var given) ? SpelledName(given.Value)! : "value";
                // Columns of text and numbers are often put into one, and each value of it is as it was, unless ints and
                // doubles are among them: a batch with no text would make doubles of the ints.
                var types = turned.Kinds?.Select(k => k.Type).ToHashSet();
                return read(values) && !turned.Steady
                       || turned.Mixes && types!.Contains(FrameType.Int)
                           && (types.Contains(FrameType.Double) || types.Contains(FrameType.Decimal));
            default:
                return false;
        }
    }
}
