using System.Collections.Concurrent;

namespace Lispish;

// A function that arrives where a fn type is declared is copied with that type, and each call of the copy is checked
// against it (ADR 0014). What fits is unchanged: anything that can be called does.
internal sealed class Contract(
    Evaluator evaluator, FunctionType type, string holder, DeclaredParameter declared, Environment scope, SExprBase original, SExprBase callee,
    Contract? earlier)
{
    // Whose checks run, as a built-in is called without one.
    public Evaluator Evaluator => evaluator;

    public FunctionType Type => type;

    public string Holder => holder;

    public DeclaredParameter Declared => declared;

    public Environment Scope => scope;

    // The function as it was before it was held to any type, which is what is keyed by which function it is.
    public SExprBase Original => original;

    // What a call runs, which differs from the original where that is a lookup.
    public SExprBase Callee => callee;

    // Whether an argument of a call may be given a type to keep.
    public bool Claims { get; } = type.Parameters.Any(Evaluator.HoldsCell) || type.Rest is { } rest && Evaluator.HoldsCell(rest)
        || type.Keys is { } keys && keys.Entries.Any(e => Evaluator.HoldsCell(e.Type));

    // What the function was held to before it arrived here.
    public Contract? Earlier => earlier;

    // The same check, made after other ones.
    public Contract After(Contract? earlier) =>
        new(evaluator, type, holder, declared, scope, original, callee, earlier) { Written = Written };

    // Where the function was passed in, if that was written.
    public SourcePosition Written { get; set; }

    public string Subject => declared.Name == Evaluator.TheResult ? "the returned function" : declared.Name;

    // Concurrent, as every thread that has the function shares these.
    private readonly ConcurrentDictionary<int, DeclaredParameter?> _arguments = new();
    private readonly ConcurrentDictionary<string, DeclaredParameter?> _keys = new();

    // What the argument at this place is held to, or null where it may be anything. Made once, as a call may be in a loop.
    public DeclaredParameter? Parameter(int index) => _arguments.TryGetValue(index, out var made)
        ? made
        : _arguments.GetOrAdd(index, Named($"argument {index + 1}",
            index < type.Parameters.Count ? type.Parameters[index] : type.Rest!));

    // What the value of this keyword is held to, or null where it may be anything.
    public DeclaredParameter? Key(string name) => _keys.TryGetValue(name, out var made)
        ? made
        : type.Keys!.Entries.FirstOrDefault(e => e.Key == name) is { } entry
            ? _keys.GetOrAdd(name, Named($":{name}", entry.Type))
            : null;

    private DeclaredParameter? Named(string place, TypeExpr of) =>
        KeptType.Asks(of) ? new($"{place} of {Subject}", of, of.ToString(), declared.At) : null;

    // Null where the result may be anything.
    public DeclaredParameter? Result { get; } = KeptType.Asks(type.Result)
        ? new(Evaluator.TheResult, type.Result, type.Result.ToString(), declared.At)
        : null;
}

public sealed partial class Evaluator
{
    private static Contract? HeldOf(SExprBase value) => value switch
    {
        ClosureValue closure => closure.Held.Value,
        BuiltinFunction builtin => builtin.Held.Value,
        GenericFunction generic => generic.Held.Value,
        _ => null
    };

    // What tells one way that a function is held from another, which is empty for one that is not. A where test reads
    // where its type was declared, so the first such scope is given too, and any others count by their identity.
    internal static string HeldKey(SExprBase value, out Environment? scope)
    {
        scope = null;
        var key = "";
        for (var held = HeldOf(value); held is not null; held = held.Earlier)
        {
            var other = 0;
            if (CallSignature.IsTested(held.Type))
            {
                if (scope is null) scope = held.Scope;
                else other = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(held.Scope);
            }

            key += $"{held.Type}\n{other}\n";
        }

        return key;
    }

    // The function itself, whatever it has been held to.
    internal static SExprBase Unheld(SExprBase value) => HeldOf(value)?.Original ?? value;

    // The value as it is to be bound, once it has been admitted. Anything but a function of a fn type is left as it is.
    private SExprBase Hold(string holder, DeclaredParameter declared, SExprBase value, Environment scope)
    {
        if (!IsCallable(value)
            || HeldType(declared.Type, value) is not { } type || !AsksAnything(type, value))
            return value;

        // One that already has the type is not held to it again, so that recursion does not add up.
        var tested = CallSignature.IsTested(type);
        var earlier = HeldOf(value);
        for (var other = earlier; other is not null; other = other.Earlier)
            if (other.Type.Equals(type) && (!tested || ReferenceEquals(other.Scope, scope)))
            {
                if (ReferenceEquals(other, earlier)) return value;
                // What the caller knows is checked last, as a result that was converted since may no longer be one.
                earlier = Without(earlier!, other);
                break;
            }

        // A keyword, map, set or vector has nowhere to keep the type, so it becomes a function that looks up as it does.
        var original = earlier?.Original ?? value;
        if (IsLookup(value)) value = LookupFunction(value);
        var contract = new Contract(this, type, holder, declared, scope, original, earlier?.Callee ?? value, earlier);
        return value switch
        {
            ClosureValue closure => closure with { Held = new(contract) },
            // These are told apart by which function they are.
            BuiltinFunction builtin when !ReferenceEquals(builtin, _apply) && !ReferenceEquals(builtin, _load) =>
                builtin with { Held = new(contract) },
            GenericFunction generic => generic with { Held = new(contract) },
            _ => value
        };
    }

    private static Contract? Without(Contract from, Contract dropped) => ReferenceEquals(from, dropped)
        ? from.Earlier
        : from.After(Without(from.Earlier!, dropped));

    private BuiltinFunction LookupFunction(SExprBase lookup) =>
        // A collection is not written out, as that would be done each time that one is passed.
        new(lookup switch { KeywordValue => lookup.ToSyntax(), MapValue => "{...}", SetValue => "#{...}", _ => "[...]" },
            (args, at) => CallLookup(lookup, [.. args], at, null));

    // The one fn type that the value arrives at. In a choice, a type that takes the function and asks nothing of it
    // wins, and with two fn types there is no telling which was meant.
    private static FunctionType? HeldType(TypeExpr type, SExprBase value)
    {
        switch (type)
        {
            case FunctionType function:
                return function;
            case BoundedType bounded:
                return HeldType(bounded.Type, value);
            case WhereType where:
                return HeldType(where.Type, value);
            case UnionType union:
                FunctionType? found = null;
                foreach (var choice in union.Choices)
                {
                    if (HeldType(choice, value) is { } function)
                    {
                        if (found is not null) return null;
                        found = function;
                    }
                    else if (Admit.Accepts(value, choice)) return null;
                }

                return found;
            default:
                return null;
        }
    }

    private static bool AsksAnything(FunctionType type, SExprBase value)
    {
        var asks = KeptType.Asks(type.Result) || type.Rest is { } rest && KeptType.Asks(rest);
        if (type.Keys is { } keys)
            foreach (var entry in keys.Entries) asks |= KeptType.Asks(entry.Type);
        foreach (var parameter in type.Parameters) asks |= KeptType.Asks(parameter);
        // With nothing to check but how many there are, a fn type that takes any number of them checks nothing.
        if (!asks) return type.Rest is null && type.Keys is null;
        return !DeclaresTheSame(type, value);
    }

    // Whether the function declares the very types that it would be held to, and so checks them itself.
    private static bool DeclaresTheSame(FunctionType type, SExprBase value)
    {
        if (value is not ClosureValue { IsVariadic: false, OptionalCount: 0, KeyCount: 0, Rules: null } closure
            || type.Rest is not null || type.Keys is not null || closure.Parameters.Length != type.Parameters.Count
            || CallSignature.IsTested(type))
            return false;

        for (var i = 0; i < type.Parameters.Count; i++)
            if (!(closure.Types?.Each[i]?.Type ?? TypeExpr.Any).Equals(type.Parameters[i]))
                return false;

        return (closure.Returns?.Type ?? TypeExpr.Any).Equals(type.Result);
    }

    // The arguments of a call of a held function, as they are to be passed on, having been checked against each type that
    // it is held to, the latest first, as that is the one the caller knows.
    private SExprBase[] AdmitHeld(Contract held, SExprBase[] args, List? call, SourcePosition at)
    {
        // Every count is looked at before any argument, and what is claimed is put off until every argument has been
        // accepted, so that a refused call claims no container.
        var claims = false;
        for (var contract = held; contract is not null; contract = contract.Earlier)
        {
            var (count, atMost) = HeldCounts(contract.Type);
            if (args.Length < count || args.Length > atMost)
                throw WrongHeldCount(contract, args.Length, at);

            claims |= contract.Claims;
        }

        if (ArgumentsTaken(held.Original) is var (required, most) && (args.Length < required || args.Length > most))
            throw WrongHeldArity(held, required, most, args.Length, at);

        var plan = claims ? new ClaimPlan() : null;
        var bound = args;
        for (var contract = held; contract is not null; contract = contract.Earlier)
        {
            var type = contract.Type;
            var checkedTo = type.Rest is null ? type.Parameters.Count : bound.Length;
            var named = type.Keys is null ? bound.Length : FirstKey(type, bound);
            for (var i = 0; i < Math.Min(checkedTo, named); i++)
                if (contract.Parameter(i) is { } declared)
                    Admit1(contract, declared, i, $"argument {i + 1}");

            for (var i = named; i + 1 < bound.Length; i += 2)
                if (bound[i] is KeywordValue keyword && contract.Key(keyword.Name) is { } declared)
                    Admit1(contract, declared, i + 1, $":{keyword.Name}");
        }

        if (plan is not null) Commit(plan, held.Holder, at);
        return bound;

        void Admit1(Contract contract, DeclaredParameter declared, int i, string place)
        {
            if (!TryAdmit(contract.Holder, declared, bound[i], contract.Scope, at, out var converted, converts: true,
                    out var tried, plan: plan, written: WrittenAt(call, args.Length, i)))
            {
                var written = ExpressionAt(call, args.Length, i);
                throw Unconverted(contract.Holder, declared.Name, declared, bound[i], tried, written, at)
                    ?? WrongHeldArgument(contract, declared, place, AsChecked(bound[i], tried), written, at);
            }
            if (ReferenceEquals(converted, bound[i])) return;
            if (ReferenceEquals(bound, args)) bound = [.. args];
            bound[i] = converted;
        }
    }

    // Each argument of a call that a fn type says something of, as a held function checks them.
    internal static IEnumerable<(string Place, TypeExpr Type, SExprBase Argument)> HeldArguments(FunctionType type, SExprBase[] args)
    {
        var named = type.Keys is null ? args.Length : FirstKey(type, args);
        var positional = Math.Min(named, type.Rest is null ? Math.Min(type.Parameters.Count, args.Length) : args.Length);
        for (var i = 0; i < positional; i++)
            yield return ($"argument {i + 1}", i < type.Parameters.Count ? type.Parameters[i] : type.Rest!, args[i]);
        for (var i = named; i + 1 < args.Length; i += 2)
            if (args[i] is KeywordValue keyword && type.Keys!.Entries.FirstOrDefault(e => e.Key == keyword.Name) is { } entry)
                yield return ($":{keyword.Name}", entry.Type, args[i + 1]);
    }

    // How many arguments a fn type takes.
    internal static (int Least, int Most) HeldCounts(FunctionType type) =>
        (type.Parameters.Count, type.Rest is null && type.Keys is null ? type.Parameters.Count : int.MaxValue);

    // Where the pairs of a keyword and its value start, which the values of other parameters may come before.
    private static int FirstKey(FunctionType type, SExprBase[] args)
    {
        var from = type.Parameters.Count;
        if (type.Rest is null) return from;
        for (var i = from + (args.Length - from) % 2; i < args.Length; i += 2)
            if (args[i] is KeywordValue keyword && type.Keys!.Entries.Any(e => e.Key == keyword.Name))
                return i;
        return args.Length;
    }

    // How many arguments the function itself takes, where that is its to say and not what it calls.
    private static (int Required, int Most)? ArgumentsTaken(SExprBase function) => function switch
    {
        GenericFunction generic => (generic.Arity, generic.Arity),
        ClosureValue closure => Taken(closure),
        BuiltinFunction { Async: { } closure } => Taken(closure),
        _ when IsLookup(function) => LookupArity(function),
        _ => null
    };

    private static (int, int) Taken(ClosureValue closure) =>
        (closure.Required, closure.TakesMore ? int.MaxValue : closure.Required + closure.OptionalCount);

    private static bool ChecksResult(Contract? held)
    {
        for (; held is not null; held = held.Earlier)
            if (held.Result is not null) return true;
        return false;
    }

    // The earliest type is checked first, as it is the nearest to the function.
    private SExprBase CheckHeldResult(Contract held, SExprBase value, SourcePosition at)
    {
        if (held.Earlier is { } earlier) value = CheckHeldResult(earlier, value, at);
        return held.Result is { } result ? CheckHeldValue(held, result, value, at) : value;
    }

    private SExprBase CheckHeldValue(Contract held, DeclaredParameter result, SExprBase value, SourcePosition at)
    {
        if (!TryAdmit(held.Holder, result, value, held.Scope, at, out var bound, converts: true, out var tried))
            throw Unconverted(held.Holder, $"the result of {held.Subject}", result, value, tried, null, AtFault(held, at))
                ?? WrongHeldResult(held, result, AsChecked(value, tried), at);
        return bound;
    }

    private SExprBase CallHeld(Contract held, SExprBase[] args, SourcePosition at, List? call)
    {
        var admitted = AdmitHeld(held, args, call, at);
        return CheckHeldResult(held, CallBuiltin((BuiltinFunction)held.Callee, admitted, at, call), at);
    }

    // Left for where the call returns, as one in tail position takes the place of its caller.
    private static void Expect(ref Pending? pending, Contract held, SourcePosition at)
    {
        for (var contract = held; contract is not null; contract = contract.Earlier)
        {
            if (contract.Result is not { } result) continue;
            var already = false;
            for (var other = pending; other is not null && !already; other = other.Earlier)
                already = other.Held is { } kept && kept.Type.Equals(contract.Type) && kept.Holder == contract.Holder
                          && ReferenceEquals(kept.Scope, contract.Scope) && kept.Subject == contract.Subject;
            if (!already)
                pending = new Pending(contract.Holder, result, contract.Scope, at) { Held = contract, Earlier = pending };
        }
    }

    private static string FunctionName(SExprBase function) => function switch
    {
        ClosureValue { Name: { } name } => name,
        BuiltinFunction { Async: { } closure } => closure.Name ?? "the function",
        BuiltinFunction builtin => builtin.Name,
        GenericFunction generic => generic.Name,
        _ => "the function"
    };

    private static string Wanted(TypeExpr type) => Description(type)
        ?? (type is NamedType { Arguments.Count: 0, Name: var name } && name is not ("nil" or "Any")
            ? Inference.Article(name)
            : type.ToString());

    private static Label[] DeclaredHere(Contract held) =>
        held.Declared.At.IsKnown ? [new Label(held.Declared.At, $"{held.Subject} is declared here")] : [];

    private static EvalException WrongHeldArgument(Contract held, DeclaredParameter declared, string place,
        SExprBase given, SExprBase? written, SourcePosition at)
    {
        var position = written?.Position is { IsKnown: true } known ? known : at;
        var (shown, kind, expected, _) = Said(declared, given);
        return new EvalException(
            $"{held.Holder}: {held.Subject} takes {Wanted(declared.Type)} as {place}, but was given {shown}, {kind}",
            position)
        {
            Explain = _ => new Diagnostic(TitleFor(declared.Type, given))
            {
                Primary = new Label(default, written is null ? $"{held.Subject} is given {shown}, {kind}" : $"this is {kind}"),
                Secondary = DeclaredHere(held),
                ExpectedIntro = $"{held.Holder} declares that {held.Subject} takes:",
                Expected = expected,
                ActualIntro = "But it was given:",
                Actual = shown,
                Hint = $"Give {held.Subject} a value that fits, or change its declared type."
            }
        };
    }

    private static EvalException WrongHeldCount(Contract held, int count, SourcePosition at)
    {
        var (takes, most) = HeldCounts(held.Type);
        var wanted = CountOfArguments(ArgumentRange(takes, most));
        return new EvalException(
            $"{held.Holder}: {held.Subject} takes {wanted}, but was called with {count}", at)
        {
            Explain = _ => new Diagnostic("Wrong number of arguments")
            {
                Primary = new Label(default, $"{Arguments(count)} given"),
                Secondary = DeclaredHere(held),
                Text = $"{held.Holder} declares {held.Subject} as {held.Type}.",
                Hint = $"Call {held.Subject} with {wanted}, or change its declared type."
            }
        };
    }

    // Where the function that does not do as its type says is at fault: where it was passed in, or else where it is.
    private static SourcePosition AtFault(Contract held, SourcePosition at) =>
        held.Written.IsKnown ? held.Written
        : held.Original is ClosureValue { DefinedAt: { IsKnown: true } defined } ? defined
        : at;

    private static Label[] CalledHere(Contract held, SourcePosition at) =>
        at.IsKnown && AtFault(held, at) != at ? [new Label(at, $"{held.Subject} is called here"), .. DeclaredHere(held)] : DeclaredHere(held);

    private static EvalException WrongHeldArity(Contract held, int required, int most, int count, SourcePosition at)
    {
        var name = FunctionName(held.Callee);
        var takes = CountOfArguments(ArgumentRange(required, most));
        return new EvalException(
            $"{held.Holder}: {held.Subject} is called with {Arguments(count)}, but {name} takes {takes}", AtFault(held, at))
        {
            Explain = _ => new Diagnostic("Wrong number of arguments")
            {
                Primary = new Label(default, $"{name} takes {takes}"),
                Secondary = CalledHere(held, at),
                Text = $"{held.Holder} declares {held.Subject} as {held.Type}.",
                Hint = $"Pass a function that takes {Arguments(count)}."
            }
        };
    }

    private static EvalException WrongHeldResult(Contract held, DeclaredParameter result, SExprBase given, SourcePosition at)
    {
        var name = FunctionName(held.Callee);
        var (shown, kind, expected, _) = Said(result, given);
        return new EvalException(
            $"{held.Holder}: {held.Subject} must give {Wanted(result.Type)}, but {name} gave {shown}, {kind}",
            AtFault(held, at))
        {
            Explain = _ => new Diagnostic("Wrong result")
            {
                Primary = new Label(default, $"{name} gave {kind}"),
                Secondary = CalledHere(held, at),
                ExpectedIntro = $"{held.Holder} declares that {held.Subject} gives:",
                Expected = expected,
                ActualIntro = $"But {name} gave:",
                Actual = shown,
                Hint = given is NilValue
                    ? $"If the result of {held.Subject} is not used, declare its result as Any, as in {AnyResult(held.Type)}."
                    : $"Pass a function that gives {Wanted(result.Type)}, or change the declared type."
            }
        };
    }

    private static FunctionType AnyResult(FunctionType type) =>
        new(type.Parameters, TypeExpr.Any, type.Rest, type.Keys);
}
