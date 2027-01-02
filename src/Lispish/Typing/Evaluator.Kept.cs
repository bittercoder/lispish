using System.Collections.Immutable;

namespace Lispish;

// The type that a container keeps, which is the one it was first declared with (ADR 0013). Scope is where its tests are
// run, and At and Name say which declaration gave it.
internal sealed record KeptType(TypeExpr Type, Environment Scope, string Name, SourcePosition At)
{
    // Any asks nothing, and a variable stands for whatever the container has.
    public static bool Asks(TypeExpr declared) => !declared.Equals(TypeExpr.Any) && !Unify.HasVariables(declared);

    // Types have to match exactly: a (Atom Integer) is not a (Atom Number).
    public bool Is(TypeExpr asked) => QueueValue.Holds(Type, asked);

    // Holds the functions in what the container already has when it is claimed, as a write does what it is given.
    public Func<SExprBase, SExprBase>? Hold { get; init; }

    // What a write is admitted as, made the first time one is.
    private DeclaredParameter? _declared;
    public DeclaredParameter Declared => _declared ??= new("item", Type, Type.ToString(), At);
}

public sealed partial class Evaluator
{
    // The types that one call is about to give containers, so that one given two of them is refused before it keeps
    // either. Deferred is what is claimed once the whole call has been accepted.
    private sealed class ClaimPlan
    {
        // Made when first needed, as most calls are given containers that already keep their types.
        private Dictionary<(object Cell, bool Key), (TypeExpr Type, string Name)>? _taken;
        private System.Collections.Generic.List<(SExprBase Value, DeclaredParameter Declared, Environment Scope)>? _deferred;

        public System.Collections.Generic.List<(SExprBase Value, DeclaredParameter Declared, Environment Scope)> Deferred =>
            _deferred ??= [];

        // The parameter or field that is being looked at, and what it clashes with.
        public string Name { get; set; } = "";
        public (string Container, bool Key, TypeExpr Type, TypeExpr Other, string Name)? Clash { get; private set; }

        public bool Take(object cell, string container, TypeExpr type, bool key = false)
        {
            _taken ??= [];
            if (!_taken.TryGetValue((cell, key), out var first))
            {
                _taken[(cell, key)] = (type, Name);
                return true;
            }

            if (QueueValue.Holds(first.Type, type)) return true;
            Clash = (container, key, type, first.Type, first.Name);
            return false;
        }

        // A copy to try one choice of a union in.
        public ClaimPlan Trial() => new() { Name = Name, _taken = _taken is null ? null : new(_taken) };

        public void Adopt(ClaimPlan trial)
        {
            if (trial._taken is not null) _taken = trial._taken;
        }
    }

    private static bool AnyHoldsCell(ImmutableArray<DeclaredParameter?> declared)
    {
        foreach (var each in declared)
            if (each is not null && HoldsCell(each.Type))
                return true;
        return false;
    }

    // A container that already keeps the type asked, with none inside it, has nothing left to claim. Seen here without a
    // walk, as most calls are given such a one.
    private static bool Settled(SExprBase value, TypeExpr type) => (value, type) switch
    {
        (AtomCell atom, NamedType { Name: "Atom", Arguments: [var item] }) =>
            !HoldsCell(item) && (atom.Kept?.Is(item) ?? false),
        (TRefCell tref, NamedType { Name: "TRef", Arguments: [var item] }) =>
            !HoldsCell(item) && (KeptOf(tref)?.Is(item) ?? false),
        (DotNetObject { Value: IKeptDictionary { Keeps: { Key: { } keys, Value: { } values } } },
            NamedType { Name: DictionaryTypes.Name, Arguments: [var key, var of] }) =>
            !HoldsCell(key) && !HoldsCell(of) && keys.Is(key) && values.Is(of),
        _ => false
    };

    private static string Noun(string container) =>
        container == "Atom" ? "atom" : container == "TRef" ? "tref" : "dictionary";

    // Looks at what a value would claim, and refuses the call where a container would be given two types.
    private void Rehearse(ClaimPlan plan, string function, SExprBase value, DeclaredParameter declared, Environment scope,
        SourcePosition at, SourcePosition written)
    {
        if (!HoldsCell(declared.Type) || Settled(value, declared.Type)) return;
        plan.Name = declared.Name;
        if (ClaimWithin(value, declared.Type, declared, scope, at, plan) || plan.Clash is not var (container, key, type, other, first))
            return;
        throw GivenTwoTypes(function, first, declared.Name, container, key, other, type, written.IsKnown ? written : at);
    }

    private static EvalException GivenTwoTypes(string function, string first, string second, string container, bool key,
        TypeExpr one, TypeExpr other, SourcePosition at)
    {
        var it = Noun(container);
        var who = first == second ? $"{second} is given" : $"{first} and {second} are given";
        var types = container == DictionaryTypes.Name
            ? $"with {(key ? "keys" : "values")} of type {one} and of type {other}"
            : $"as ({container} {one}) and as ({container} {other})";
        var article = it == "atom" ? "An" : "A";
        return new EvalException($"{function}: {who} one {it}, {types}", at)
        {
            Explain = _ => new Diagnostic("Wrong type")
            {
                Primary = new Label(default, $"this {it} would have two types"),
                Text = $"{who} one {it}, {types}.",
                Hint = $"{article} {it} keeps one type. Declare the same type in both places, or pass another {it}."
            }
        };
    }

    // Gives the containers of a call what was put off until it had been accepted.
    private void Commit(ClaimPlan plan, string function, SourcePosition at)
    {
        foreach (var (value, declared, scope) in plan.Deferred)
            if (!Claim(value, declared.Type, declared, scope, at))
                throw WrongType(function, declared, value, default, at);
        plan.Deferred.Clear();
    }

    // Whether a value of the type may hold a container that the type says the contents of.
    internal static bool HoldsCell(TypeExpr type) =>
        type is NamedType { Name: "Atom" or "TRef", Arguments.Count: > 0 }
            or NamedType { Name: DictionaryTypes.Name, Arguments.Count: 2 }
        || AnyPart(type, HoldsCell);

    // Whether the question is true of a type that this one is written with.
    private static bool AnyPart(TypeExpr type, Func<TypeExpr, bool> asked) => type switch
    {
        NamedType named => AnyOf(named.Arguments, asked),
        RunType declared => AnyOf(declared.Arguments, asked),
        UnionType union => AnyOf(union.Choices, asked),
        IntersectionType all => AnyOf(all.All, asked),
        TupleType tuple => AnyOf(tuple.Items, asked),
        ShapeType shape => AnyOf(shape, asked),
        BoundedType bounded => asked(bounded.Type),
        WhereType where => asked(where.Type),
        _ => false
    };

    private static bool AnyOf(IReadOnlyList<TypeExpr> types, Func<TypeExpr, bool> asked)
    {
        for (var i = 0; i < types.Count; i++)
            if (asked(types[i]))
                return true;
        return false;
    }

    private static bool AnyOf(ShapeType shape, Func<TypeExpr, bool> asked)
    {
        for (var i = 0; i < shape.Entries.Count; i++)
            if (asked(shape.Entries[i].Type))
                return true;
        return false;
    }

    // Gives each container in a value that has been admitted its type, if it has none yet. False where one keeps another
    // type, as where one atom is in two places that are declared differently.
    private bool Claim(SExprBase value, TypeExpr type, DeclaredParameter declared, Environment scope, SourcePosition at) =>
        !HoldsCell(type) || ClaimWithin(value, type, declared, scope, at);

    // Apart, as what the local function reads is allocated on entry to the method that declares it.
    private bool ClaimWithin(SExprBase value, TypeExpr type, DeclaredParameter declared, Environment scope,
        SourcePosition at, ClaimPlan? plan = null)
    {
        bool Of(SExprBase held, TypeExpr asked) =>
            !HoldsCell(asked) || ClaimWithin(held, asked, declared, scope, at, plan);
        switch (value, type)
        {
            case (AtomCell atom, NamedType { Name: "Atom", Arguments: [var item] }):
                return (plan is null ? ClaimAtom(atom, item, declared, scope, at)
                           : !KeptType.Asks(item) || (atom.Kept?.Is(item) ?? plan.Take(atom, "Atom", item)))
                       && Of(atom.Value, item);
            case (TRefCell tref, NamedType { Name: "TRef", Arguments: [var item] }):
                return (plan is null ? ClaimTRef(tref, item, declared, scope, at)
                           : !KeptType.Asks(item) || (KeptOf(tref)?.Is(item) ?? plan.Take(tref, "TRef", item)))
                       // Reading it makes a transaction depend on it, so only where there is more to claim inside.
                       && (!HoldsCell(item) || Of(Transaction.Current?.Read(tref) ?? tref.Value, item));
            case (DotNetObject { Value: IKeptDictionary dictionary },
                NamedType { Name: DictionaryTypes.Name, Arguments: [var key, var of] }):
                return (plan is null ? ClaimDictionary(dictionary, key, of, declared, scope, at)
                           : Planned(dictionary, key, dictionary.Keeps?.Key, plan, key: true)
                             && Planned(dictionary, of, dictionary.Keeps?.Value, plan, key: false))
                       && (!HoldsCell(key) && !HoldsCell(of)
                           || DictionaryTypes.Entries(dictionary).All(e => Of(e.Key, key) && Of(e.Value, of)));
            case (_, UnionType union):
                // A choice that claims nothing is taken before one that does.
                var chosen = union.Choices.FirstOrDefault(c => !HoldsCell(c) && Fits(value, c, scope, at));
                // A choice that the call has already given another type is not the one taken.
                if (chosen is null && plan is not null)
                    foreach (var choice in union.Choices.Where(c => Fits(value, c, scope, at)))
                    {
                        var trial = plan.Trial();
                        if (!ClaimWithin(value, choice, declared, scope, at, trial)) continue;
                        plan.Adopt(trial);
                        return true;
                    }

                chosen ??= union.Choices.FirstOrDefault(c => Fits(value, c, scope, at));
                return chosen is null || Of(value, chosen);
            case (_, IntersectionType all):
                return all.All.All(t => Of(value, t));
            case (_, BoundedType bounded):
                return Of(value, bounded.Type);
            case (_, WhereType where):
                return Of(value, where.Type);
            case (MapValue map, ShapeType shape):
                return shape.Entries.All(e =>
                    !map.Items.TryGetValue(new KeywordValue(e.Key), out var held) || Of(held, e.Type));
            case (MapValue map, NamedType { Arguments: [var key, var of] }):
                return map.Items.All(e => Of(e.Key, key) && Of(e.Value, of));
            case (VectorValue vector, TupleType tuple):
                return vector.Items.Zip(tuple.Items).All(p => Of(p.First, p.Second));
            case (RecordValue { Type.Sum: not null } record, _) when TypeArguments.Applied(type) is (_, { Count: > 0 } arguments):
                return TypeArguments.Plan(record.Type, arguments).All(f => Of(record.Values[f.Index], f.Type));
            case (VectorValue vector, NamedType { Arguments: [var item] }):
                return vector.Items.All(held => Of(held, item));
            case (SetValue set, NamedType { Arguments: [var item] }):
                return set.Items.All(held => Of(held, item));
            case (DotNetObject, NamedType { Name: "Array" or "Seq", Arguments: [var item] }) when TypeRules.Items(value) is { } items:
                return items.All(held => Of(held, item));
            case (ISequence sequence, NamedType { Arguments: [var item] }):
                // What is yet to be made is claimed as it is checked.
                while (sequence is ConsSequence cons)
                {
                    if (!Of(cons.Head, item)) return false;
                    sequence = cons.Tail;
                }

                return sequence switch
                {
                    List list => list.All(held => Of(held, item)),
                    VectorValue rest => rest.Items.All(held => Of(held, item)),
                    VectorTail tail => tail.Items.Skip(tail.Start).All(held => Of(held, item)),
                    _ => true
                };
            default:
                return true;
        }
    }

    private static bool Planned(IKeptDictionary dictionary, TypeExpr type, KeptType? kept, ClaimPlan plan, bool key) =>
        !KeptType.Asks(type) || (kept?.Is(type) ?? plan.Take(dictionary, DictionaryTypes.Name, type, key));

    // Asked first in each, so that a container that has its type costs nothing more.
    private bool ClaimAtom(AtomCell atom, TypeExpr item, DeclaredParameter declared, Environment scope, SourcePosition at) =>
        !KeptType.Asks(item) || (atom.Kept?.Is(item) ?? false) || ClaimNew(atom, item, declared, scope, at);

    private bool ClaimTRef(TRefCell tref, TypeExpr item, DeclaredParameter declared, Environment scope, SourcePosition at) =>
        !KeptType.Asks(item) || (KeptOf(tref)?.Is(item) ?? false) || ClaimNew(tref, item, declared, scope, at);

    private bool ClaimDictionary(IKeptDictionary dictionary, TypeExpr key, TypeExpr value, DeclaredParameter declared,
        Environment scope, SourcePosition at)
    {
        while (true)
        {
            var seen = dictionary.Keeps;
            var (keys, values) = (seen?.Key, seen?.Value);
            if (KeptType.Asks(key) && keys is not null && !keys.Is(key)
                || KeptType.Asks(value) && values is not null && !values.Is(value))
                return false;
            var newKey = keys is null && KeptType.Asks(key);
            var newValue = values is null && KeptType.Asks(value);
            if (!newKey && !newValue) return true;
            if (!AllEntriesFit(dictionary, newKey ? key : null, newValue ? value : null, scope, at)) return false;

            var keeps = new DictionaryKeeps(
                newKey ? Keeping(key, declared, scope) : keys,
                newValue ? Keeping(value, declared, scope) : values,
                (kept, given, operation, argument, isKey) => TryAdmit(operation, kept.Declared, given, kept.Scope, default,
                    out var held)
                    ? held
                    : throw WrongWrite(operation, DictionaryTypes.Name, kept, given, argument, isKey ? "key" : "value"),
                (kept, given) => TryAdmit("put!", kept.Declared, given, kept.Scope, default, out _));
            if (!dictionary.Keep(seen, keeps)) continue;
            dictionary.HoldAsWritten();
            return true;
        }
    }

    private bool AllEntriesFit(IKeptDictionary dictionary, TypeExpr? key, TypeExpr? value, Environment scope,
        SourcePosition at) =>
        DictionaryTypes.Entries(dictionary).All(e => (key is null || Fits(e.Key, key, scope, at))
                                                     && (value is null || Fits(e.Value, value, scope, at)));

    // The scope is kept only for a test, as it holds on to all that is bound where the type is declared.
    private KeptType Keeping(TypeExpr type, DeclaredParameter declared, Environment scope)
    {
        var kept = RunsNoTest(NilValue.Instance, type) && !CallSignature.IsTested(type)
                   && !HoldsFunction(type) ? _global : scope;
        return new(type, kept, declared.Name, declared.At)
        {
            Hold = Walks(type) ? value => HoldItem(declared.Name, declared, "the value", value, type, kept) : null
        };
    }

    // Apart, as what the test reads is allocated on entry to the method that declares it.
    private bool ClaimNew(SExprBase cell, TypeExpr item, DeclaredParameter declared, Environment scope, SourcePosition at)
    {
        var kept = Keeping(item, declared, scope);
        bool Admits(SExprBase held) => Fits(held, item, scope, at);
        return cell switch
        {
            AtomCell atom => atom.Claim(kept, Admits),
            TRefCell tref when Transaction.Current is { } transaction => transaction.Claim(tref, kept, Admits),
            TRefCell tref => Transaction.ClaimNow(tref, kept, Admits),
            _ => true
        };
    }

    internal static KeptType? KeptOf(TRefCell cell) =>
        Transaction.Current is { } transaction ? transaction.KeptOf(cell) : Transaction.Settled(cell).Kept;

    // A value written to an atom or a tref, as it is to hold it. Argument is the one of the call that the value comes from.
    private SExprBase Written(string name, string container, KeptType? kept, SExprBase value, int argument,
        SourcePosition at)
    {
        if (kept is null) return value;
        if (TryAdmit(name, kept.Declared, value, kept.Scope, at, out var held)) return held;
        throw WrongWrite(name, container, kept, value, argument);
    }

    // Which item of a collection that was refused is the wrong one, to follow what was expected of the whole.
    private string ItemRefused(KeptType kept, SExprBase given) =>
        Admit.FirstRefusal(given, kept.Type, written: false, Passes(kept.Scope, default))
            is { Trouble: Trouble.Wrong, Path.Count: > 0 } found
            ? $", with {Inference.Article(found.Type.ToString())} as {Where(found, "it")}"
            : "";

    // A value as a container of the type would hold it, such as the enum value that a keyword stands for.
    internal static SExprBase AsHeld(SExprBase value, KeptType? kept)
    {
        if (kept is null) return value;
        var converted = Converted(value, kept.Type);
        return kept.Hold is { } hold ? hold(converted) : converted;
    }

    private EvalException WrongWrite(string name, string container, KeptType kept, SExprBase given, int argument,
        string? part = null)
    {
        var it = Noun(container);
        var (shown, kind, expected, _) = Said(kept.Declared, given);
        var holds = part is null ? $"holds {kept.Type}" : $"has {part}s of type {kept.Type}";
        var said = $"was given {shown}, {kind}";
        var note = $"this gives {kind}";
        var asks = part is null ? $"{name} expects the {it}'s new value to be:" : $"{name} expects the {part} to be:";
        var definition = WithDefinition(kept.Type, expected);
        Func<SExprBase, SourcePosition>? within = null;

        var found = Admit.FirstRefusal(given, kept.Type, written: false, Passes(kept.Scope, default));
        if (found is { Path.Count: > 0, Trouble: Trouble.Wrong or Trouble.MissingKey or Trouble.Count })
        {
            var where = Where(found, part is null ? "the value" : $"the {part}");
            within = found.PositionIn;
            if (found.Trouble == Trouble.Wrong)
            {
                var leaf = kept.Declared with { Type = found.Type, Written = found.Type.ToString() };
                var (item, itemKind, itemExpected, _) = Said(leaf, found.Value);
                (said, note, shown) = ($"{where} is {item}, {itemKind}", $"{where} is {itemKind}", item);
                (asks, definition) = ($"{name} expects {where} to be:", WithDefinition(found.Type, itemExpected));
            }
            else (said, note) = ($"{where} {Lacks(found)}", $"{where} {Lacks(found)}");
        }

        return EvalException.Blaming($"{name}: this {it} {holds}, but {said}",
            new Blame(argument, name, expected, given)
            {
                Fault = (TitleFor(kept.Type, given), note),
                Wanted = (asks, definition, shown),
                Within = within,
                Hint = (part is null ? $"The {it} was first declared ({container} {kept.Type}), and keeps that type. "
                        : $"The dictionary was first declared with {part}s of type {kept.Type}, and keeps that type. ")
                    + $"Write a {part ?? "value"} of that type, or use another {it}."
            });
    }
}
