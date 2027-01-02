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

    // The value, or, once a type has been claimed, a Claimed that holds both, so that they change together.
    private object _state;

    public AtomCell(SExprBase value) => _state = value;

    private sealed record Claimed(SExprBase Value, KeptType Kept);

    /// <summary>What the atom holds now, to pass to <see cref="Replace"/>.</summary>
    internal object State => Volatile.Read(ref _state);

    internal static SExprBase ValueIn(object state) => state is Claimed claimed ? claimed.Value : (SExprBase)state;

    internal static KeptType? KeptIn(object state) => (state as Claimed)?.Kept;

    internal KeptType? Kept => KeptIn(State);

    // Puts the value in the atom if it is still as it was seen, keeping its type.
    internal bool Replace(object seen, SExprBase value) => ReferenceEquals(
        Interlocked.CompareExchange(ref _state, seen is Claimed claimed ? claimed with { Value = value } : value, seen), seen);

    // Gives the atom the type, if it has none and what it holds is of it. True where it then keeps that type.
    internal bool Claim(KeptType kept, Func<SExprBase, bool> admits)
    {
        while (true)
        {
            var state = State;
            if (state is Claimed already) return already.Kept.Is(kept.Type);
            if (!admits((SExprBase)state)) return false;
            // A keyword held for an enum becomes its value, as it would on a write.
            var held = Evaluator.AsHeld((SExprBase)state, kept);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _state, new Claimed(held, kept), state), state))
                return true;
        }
    }

    internal Watching Watching { get; } = new();

    public SExprBase Value => ValueIn(State);

    /// <summary>Puts <paramref name="value"/> in the cell if it still holds <paramref name="expected"/> (the very object).</summary>
    /// <exception cref="InvalidOperationException">The value is not of the type that the atom keeps.</exception>
    public bool CompareAndSet(SExprBase expected, SExprBase value)
    {
        while (true)
        {
            var state = State;
            if (!ReferenceEquals(ValueIn(state), expected)) return false;
            Require(KeptIn(state), value);
            if (Replace(state, value)) return true;
        }
    }

    /// <summary>Puts <paramref name="value"/> in the cell.</summary>
    /// <exception cref="InvalidOperationException">The value is not of the type that the atom keeps.</exception>
    public void Set(SExprBase value)
    {
        while (true)
        {
            var state = State;
            Require(KeptIn(state), value);
            if (Replace(state, value)) return;
        }
    }

    private static void Require(KeptType? kept, SExprBase value)
    {
        if (kept is not null && !Admit.Accepts(value, kept.Type))
            throw new InvalidOperationException($"This atom holds {kept.Type}, but was given {value.ToSyntax()}");
    }

    // A cell is the same as itself only: reading it twice may give different values.
    public bool Equals(AtomCell? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    public override string ToSyntax() => CellSyntax.Write(this, "atom", Value);
}

public sealed partial class Evaluator
{
    /// <summary>Whether a value can be shared between processes, because nothing in it can be changed.</summary>
    internal static bool IsImmutable(SExprBase value) => value switch
    {
        IntValue or BigIntValue or RatioValue or DecimalValue or StringValue or FloatValue or DoubleValue or ByteValue
            or CharacterValue or Symbol or KeywordValue or NilValue or BooleanValue or PidValue or RefValue
            or BuiltinFunction or AtomCell or AgentCell or TRefCell or QueueValue or ChanValue => true,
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
            signature: ["x"], doc: "True if x can be shared between processes, because nothing in it can be changed.");
        DefineBuiltin("atom", (args, at) =>
        {
            if (args.Count == 0) throw EvalException.Misused("atom takes a value, then options");
            var cell = new AtomCell(args[0]);
            SetValidatorOption("atom", args, cell.Watching, cell.Value, at);
            return cell;
        },
            signature: ["value", "&key", "validator", "meta"], doc: "Makes an atom, a cell that holds one value and can be read and changed from any process. The value should be immutable. A validator is asked before each change; with none, any value is accepted.");
        DefineBuiltin("atom?", args => Boolean(One("atom?", args) is AtomCell),
            signature: ["x"], doc: "True if x is an atom.");
        DefineBuiltin("deref", args => Deref(One("deref", args)),
            signature: ["atom-agent-or-tref"], doc: "The value an atom, an agent or a tref holds. In dosync, a tref gives what the transaction sees.");
        DefineBuiltin("reset!", (args, at) =>
        {
            if (args.Count != 2) throw EvalException.Misused("reset! takes an atom or a tref, and a value");
            if (args[0] is TRefCell tref)
            {
                return ChangeInTransaction("reset!", tref, args[1], 1, at);
            }

            var cell = Cell("reset!", args[0], 0);
            RefuseInTransaction("reset! of an atom", at);
            var state = cell.State;
            var value = Written("reset!", "Atom", AtomCell.KeptIn(state), args[1], 1, at);
            Validate("reset!", cell.Watching, value, at);
            while (!cell.Replace(state, value))
            {
                // Claimed since the value was admitted.
                var next = cell.State;
                if (AtomCell.KeptIn(next) != AtomCell.KeptIn(state))
                    value = Written("reset!", "Atom", AtomCell.KeptIn(next), args[1], 1, at);
                state = next;
            }

            Notify(cell, cell.Watching, AtomCell.ValueIn(state), value, at);
            return value;
        },
            signature: ["atom-or-tref", "value"], doc: "Puts the value in the atom or tref, and gives it. A tref can only be changed in dosync, and an atom only outside it.");
        DefineBuiltin("compare-and-set!", (args, at) =>
        {
            if (args.Count != 3) throw EvalException.Misused("compare-and-set! takes an atom or a tref, the value it should hold, and a new one");
            if (args[0] is TRefCell tref)
            {
                var transaction = CurrentTransaction("compare-and-set!", at);
                if (!transaction.Read(tref).Equals(AsHeld(args[1], transaction.KeptOf(tref)))) return Boolean(false);
                ChangeInTransaction("compare-and-set!", tref, args[2], 2, at);
                return Boolean(true);
            }

            var cell = Cell("compare-and-set!", args[0], 0);
            RefuseInTransaction("compare-and-set! of an atom", at);
            var current = cell.Value;
            if (!current.Equals(AsHeld(args[1], cell.Kept))) return Boolean(false);
            while (true)
            {
                var state = cell.State;
                if (!ReferenceEquals(AtomCell.ValueIn(state), current)) return Boolean(false);
                var value = Written("compare-and-set!", "Atom", AtomCell.KeptIn(state), args[2], 2, at);
                Validate("compare-and-set!", cell.Watching, value, at);
                // Only a claim can stop this while the value stays, and then the new value is admitted again.
                if (!cell.Replace(state, value)) continue;
                Notify(cell, cell.Watching, current, value, at);
                return Boolean(true);
            }
        },
            signature: ["atom-or-tref", "expected", "value"], doc: "Puts the value in the atom or tref if it holds the expected one, and says whether it did.");

        // (swap! atom f arg...) puts (f value arg...) in the atom, and gives that. If another process changed the atom while f
        // ran, f is run again on what it holds now, so f should have no effect of its own.
        _core.Define("swap!", new BuiltinFunction("swap!", (args, at) =>
        {
            if (args.Count < 2)
                throw Wrong("swap! takes an atom or a tref, a function, and any arguments to it", at, "Wrong number of arguments",
                    "swap! needs a function to apply", "Give the function that makes the new value, as in (swap! total inc).");
            var tref = args[0] as TRefCell;
            var cell = tref is null ? Cell("swap!", args[0], 0) : null;
            RequireCallable("swap!", args[1], tref is null ? "atom" : "tref");
            if (tref is not null)
            {
                var seen = CurrentTransaction("swap!", at).Read(tref);
                var changed = Invoke(args[1], [seen, .. args.Skip(2)], at);
                return ChangeInTransaction("swap!", tref, changed, 1, at);
            }

            RefuseInTransaction("swap! of an atom", at);
            while (true)
            {
                var state = cell!.State;
                var old = AtomCell.ValueIn(state);
                var call = new SExprBase[args.Count - 1];
                call[0] = old;
                for (var i = 2; i < args.Count; i++) call[i - 1] = args[i];
                var value = Written("swap!", "Atom", AtomCell.KeptIn(state), Invoke(args[1], call, at), 1, at);
                Validate("swap!", cell.Watching, value, at);
                if (!cell.Replace(state, value)) continue;
                Notify(cell, cell.Watching, old, value, at);
                return value;
            }
        }) { Signature = new CallSignature("swap!", ["atom-or-tref", "f", "& args"]), Doc = "Puts (f value args...) in the atom or tref, and gives that. If another process changed an atom while f ran, f is run again on what it holds now, so f should have no effect of its own. A tref can only be changed in dosync." });

        DefineBuiltin("commute!", (args, at) =>
        {
            if (args.Count < 2)
                throw Wrong("commute! takes a tref, a function, and any arguments to it", at, "Wrong number of arguments",
                    "commute! needs a function to apply", "Give the function that makes the new value, as in (commute! total inc).");
            if (args[0] is not TRefCell tref)
                throw EvalException.Blaming($"commute!: expected a tref, got {args[0].ToSyntax()}",
                    new Blame(0, "commute!", "a tref", args[0])
                    {
                        Hint = args[0] is AtomCell ? "Change an atom with swap!, outside dosync." : null
                    });
            RequireCallable("commute!", args[1], "tref");
            var function = args[1];
            var rest = args.Skip(2).ToArray();
            CurrentTransaction("commute!", at).Commute(tref, value =>
            {
                var changed = Invoke(function, [value, .. rest], at);
                RequireTransactional("commute!", changed, at);
                return Written("commute!", "TRef", KeptOf(tref), changed, 1, at);
            });
            return NilValue.Instance;
        },
            signature: ["tref", "f", "& args"], doc: "Changes the tref to (f value args...) when the transaction commits, using the value it holds then, so that transactions that commute the same tref don't make each other run again. Gives nil. The order they commit in should not matter, as with adding or conj to a set.");

        DefineBuiltin("add-watch", args =>
        {
            if (args.Count != 3) throw EvalException.Misused("add-watch takes an atom, an agent or a tref, a key and a function");
            var watching = WatchingOf("add-watch", args[0]);
            Function(args[2], "add-watch", 2);
            watching.Add(args[1], args[2]);
            return args[0];
        },
            signature: ["ref", "key", "f"], doc: "Calls (f key ref old new) after each change of the atom, agent or tref. A watch added with a key that has one replaces it.");
        DefineBuiltin("remove-watch", args =>
        {
            if (args.Count != 2) throw EvalException.Misused("remove-watch takes an atom, an agent or a tref, and a key");
            WatchingOf("remove-watch", args[0]).Remove(args[1]);
            return args[0];
        },
            signature: ["ref", "key"], doc: "Takes away the watch that was added with the key.");
        DefineBuiltin("set-validator!", (args, at) =>
        {
            if (args.Count != 2) throw EvalException.Misused("set-validator! takes an atom, an agent or a tref, and a function or nil");
            SetValidator("set-validator!", WatchingOf("set-validator!", args[0]), Deref(args[0]), args[1], at);
            return NilValue.Instance;
        },
            signature: ["ref", "f"], doc: "Asks f before each change from now on, and refuses the change unless it gives true. nil takes it away.");
        DefineBuiltin("get-validator", args => WatchingOf("get-validator", One("get-validator", args)).Validator ?? NilValue.Instance,
            signature: ["ref"], doc: "The validator of an atom, agent or tref, or nil.");
    }

    private static void RequireCallable(string name, SExprBase function, string kind)
    {
        if (IsCallable(function)) return;
        throw EvalException.Blaming($"{name}: expected a function, got {function.ToSyntax()}",
            new Blame(1, name, "Function", function)
            {
                Hint = $"{name} calls the function with the value it holds. To set the {kind} to {Blame.Shown(function)}, use reset!."
            });
    }

    private static SExprBase Deref(SExprBase value) => value switch
    {
        AtomCell atom => atom.Value,
        AgentCell agent => agent.Value,
        TRefCell tref => Transaction.Current is { } transaction ? transaction.Read(tref) : tref.Value,
        _ => throw EvalException.Blaming($"deref: expected an atom, an agent or a tref, got {value.ToSyntax()}",
            new Blame(0, "deref", "an atom, an agent or a tref", value))
    };

    private static Watching WatchingOf(string name, SExprBase value) => value switch
    {
        AtomCell atom => atom.Watching,
        AgentCell agent => agent.Watching,
        TRefCell tref => tref.Watching,
        _ => throw EvalException.Blaming($"{name}: expected an atom, an agent or a tref, got {value.ToSyntax()}",
            new Blame(0, name, "an atom, an agent or a tref", value))
    };

    // The options of atom and tref, which are what follows the value.
    private void SetValidatorOption(string name, IReadOnlyList<SExprBase> args, Watching watching, SExprBase value, SourcePosition at)
    {
        var options = Options(name, new List([.. args.Skip(1)]), 1, "validator", "meta");
        if (options.TryGetValue("validator", out var validator)) SetValidator(name, watching, value, validator.Value, at);
    }

    private void SetValidator(string name, Watching watching, SExprBase current, SExprBase validator, SourcePosition at)
    {
        if (validator is NilValue)
        {
            watching.Validator = null;
            return;
        }

        if (!IsCallable(validator))
            throw Wrong($"{name}: a validator is a function, got {validator.ToSyntax()}", at,
                "Not a validator", "a validator is a function of the new value", "Give a function such as even?, or nil for none.");
        if (!Answer(Invoke(validator, [current], at), name, at)) throw Refused(name, current, at);
        watching.Validator = validator;
    }

    private void Validate(string name, Watching watching, SExprBase value, SourcePosition at)
    {
        if (watching.Validator is { } validator && !Answer(Invoke(validator, [value], at), name, at)) throw Refused(name, value, at);
    }

    private static EvalException Refused(string name, SExprBase value, SourcePosition at) =>
        Wrong($"{name}: the validator refused {value.ToSyntax()}", at, "The validator refused a value",
            "this would have held a value that is not allowed", "The value was left as it was. Give a value that the validator accepts.");

    private void Notify(SExprBase reference, Watching watching, SExprBase old, SExprBase value, SourcePosition at)
    {
        foreach (var (key, function) in watching.Watches) Invoke(function, [key, reference, old, value], at);
    }

    private static AtomCell Cell(string name, SExprBase value, int argument) => value is AtomCell cell
        ? cell
        : throw EvalException.Blaming($"{name}: expected an atom or a tref, got {value.ToSyntax()}",
            new Blame(argument, name, "an atom or a tref", value));
}
