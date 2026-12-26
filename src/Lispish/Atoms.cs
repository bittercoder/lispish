using System.Collections.Immutable;

namespace Lispish;

/// <summary>
/// A cell that holds one value, which can be read and changed from any process. The value it holds should be immutable,
/// so that what is read is never changed by another process. <c>swap!</c> changes it by compare-and-swap, so no change is lost.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record AtomCell : AtomBase
{
    internal override string KindName => "Atom";

    private SExprBase _value;

    public AtomCell(SExprBase value) => _value = value;

    public SExprBase Value => Volatile.Read(ref _value);

    /// <summary>Puts <paramref name="value"/> in the cell if it still holds <paramref name="expected"/> (the very object).</summary>
    public bool CompareAndSet(SExprBase expected, SExprBase value) =>
        ReferenceEquals(Interlocked.CompareExchange(ref _value, value, expected), expected);

    public void Set(SExprBase value) => Volatile.Write(ref _value, value);

    // A cell is the same as itself only: reading it twice may give different values.
    public bool Equals(AtomCell? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    // The atoms being written on this thread, as one can hold itself, maybe by way of others.
    [ThreadStatic] private static HashSet<AtomCell>? _writing;

    public override string ToSyntax()
    {
        var writing = _writing ??= new(ReferenceEqualityComparer.Instance);
        if (!writing.Add(this)) return "#<atom ...>";
        try
        {
            return $"#<atom {Value.ToSyntax()}>";
        }
        finally
        {
            writing.Remove(this);
        }
    }
}

public sealed partial class Evaluator
{
    /// <summary>Whether a value can be shared between processes, because nothing in it can be changed.</summary>
    internal static bool IsImmutable(SExprBase value) => value switch
    {
        IntValue or BigIntValue or RatioValue or DecimalValue or StringValue or FloatValue or DoubleValue or ByteValue
            or CharacterValue or Symbol or KeywordValue or NilValue or BooleanValue or PidValue or RefValue
            or BuiltinFunction or AtomCell or ChanValue => true,
        // A function made at the top level holds only what every process shares; one made inside another holds its variables.
        ClosureValue closure => closure.Environment.IsTop,
        List list => list.All(IsImmutable),
        VectorValue vector => vector.Items.All(IsImmutable),
        MapValue map => map.Items.All(e => IsImmutable(e.Key) && IsImmutable(e.Value)),
        SetValue set => set.Items.All(IsImmutable),
        RecordValue record => record.Values.All(IsImmutable),
        FrameValue frame => frame.IsImmutable,
        GroupedFrameValue grouped => grouped.Frame.IsImmutable && grouped.KeyColumns.All(c => c.IsImmutable),
        FrameRows rows => rows.Frame.IsImmutable,
        LazyFrameValue plan => Evaluator.IsImmutablePlan(plan.Plan),
        DotNetObject { Value: string or Guid or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Uri or Enum } => true,
        _ => false // a closure inside another function holds its variables, a lazy sequence its progress, and a pair or a .NET object can be changed
    };

    private void DefineAtoms()
    {
        DefineBuiltin("immutable?", args => Boolean(One("immutable?", args) is var value && IsImmutable(value)),
            signature: "x", doc: "True if x can be shared between processes, because nothing in it can be changed.");
        DefineBuiltin("atom", args => new AtomCell(One("atom", args)),
            signature: "value", doc: "Makes an atom, a cell that holds one value and can be read and changed from any process. The value should be immutable.");
        DefineBuiltin("atom?", args => Boolean(One("atom?", args) is AtomCell),
            signature: "x", doc: "True if x is an atom.");
        DefineBuiltin("deref", args => Cell("deref", One("deref", args), 0).Value,
            signature: "atom", doc: "The value an atom holds.");
        DefineBuiltin("reset!", args => args.Count == 2
            ? Reset(Cell("reset!", args[0], 0), args[1])
            : throw new EvalException("reset! takes an atom and a value", default),
            signature: "atom value", doc: "Puts the value in the atom, and gives it.");
        DefineBuiltin("compare-and-set!", args =>
        {
            if (args.Count != 3) throw new EvalException("compare-and-set! takes an atom, the value it should hold, and a new one", default);
            var cell = Cell("compare-and-set!", args[0], 0);
            var current = cell.Value;
            return Boolean(current.Equals(args[1]) && cell.CompareAndSet(current, args[2]));
        },
            signature: "atom expected value", doc: "Puts the value in the atom if it holds the expected one, and says whether it did.");

        // (swap! atom f arg...) puts (f value arg...) in the atom, and gives that. If another process changed the atom while f
        // ran, f is run again on what it holds now, so f should have no effect of its own.
        _core.Define("swap!", new BuiltinFunction("swap!", (args, at) =>
        {
            if (args.Count < 2) throw new EvalException("swap! takes an atom, a function, and any arguments to it", at);
            var cell = Cell("swap!", args[0], 0);
            if (!DotNet.IsFunction(args[1]))
                throw EvalException.Blaming($"swap!: expected a function, got {args[1].ToSyntax()}",
                    new Blame(1, "swap!", "Function", args[1])
                    {
                        Hint = "swap! calls the function with the atom's value. "
                               + $"To set the atom to {Blame.Shown(args[1])}, use reset!."
                    });
            while (true)
            {
                var old = cell.Value;
                var call = new SExprBase[args.Count - 1];
                call[0] = old;
                for (var i = 2; i < args.Count; i++) call[i - 1] = args[i];
                var value = Invoke(args[1], call, at);
                if (cell.CompareAndSet(old, value)) return value;
            }
        }) { Signature = "atom f & args", Doc = "Puts (f value args...) in the atom, and gives that. If another process changed the atom while f ran, f is run again on what it holds now, so f should have no effect of its own." });
    }

    private static SExprBase Reset(AtomCell cell, SExprBase value)
    {
        cell.Set(value);
        return value;
    }

    private static AtomCell Cell(string name, SExprBase value, int argument) => value is AtomCell cell
        ? cell
        : throw EvalException.Blaming($"{name}: expected an atom, got {value.ToSyntax()}", new Blame(argument, name, "atom", value));
}
