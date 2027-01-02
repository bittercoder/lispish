namespace Lispish;

// A function that arrives where a fn type is declared is copied with that type, and each call of the copy is checked
// against it (ADR 0014). What fits is unchanged: anything that can be called does.
internal sealed class Contract(
    Evaluator evaluator, FunctionType type, string holder, DeclaredParameter declared, Environment scope, SExprBase original, Contract? earlier)
{
    // Whose checks run, as a built-in is called without one.
    public Evaluator Evaluator => evaluator;

    public FunctionType Type => type;

    public string Holder => holder;

    public DeclaredParameter Declared => declared;

    public Environment Scope => scope;

    // The function as it was before it was held to any type, which is what is keyed by which function it is.
    public SExprBase Original => original;

    // What the function was held to before it arrived here.
    public Contract? Earlier => earlier;

    // Where the function was passed in, if that was written.
    public SourcePosition Written { get; set; }

    public string Subject => declared.Name == Evaluator.TheResult ? "the returned function" : declared.Name;

    private DeclaredParameter?[]? _parameters;
    private DeclaredParameter? _rest;

    public DeclaredParameter Parameter(int index) => index < type.Parameters.Count
        ? (_parameters ??= new DeclaredParameter?[type.Parameters.Count])[index] ??= Argument(index, type.Parameters[index])
        : _rest is { } rest && rest.Name == Named(index) ? rest : _rest = Argument(index, type.Rest!);

    private DeclaredParameter Argument(int index, TypeExpr of) => new(Named(index), of, of.ToString(), declared.At);

    private string Named(int index) => $"argument {index + 1} of {Subject}";

    // Null where the result may be anything.
    public DeclaredParameter? Result { get; } = Asks(type.Result)
        ? new(Evaluator.TheResult, type.Result, type.Result.ToString(), declared.At)
        : null;

    // A part with a type variable is not checked.
    public static bool Asks(TypeExpr part) => !part.Equals(TypeExpr.Any) && !Unify.HasVariables(part);
}

public sealed partial class Evaluator
{
    private static Contract? HeldOf(SExprBase value) => value switch
    {
        ClosureValue closure => closure.Held.Value,
        BuiltinFunction builtin => builtin.Held.Value,
        _ => null
    };

    // The function itself, whatever it has been held to.
    internal static SExprBase Unheld(SExprBase value) => HeldOf(value)?.Original ?? value;

    // The value as it is to be bound, once it has been admitted. Anything but a function of a fn type is left as it is.
    private SExprBase Hold(string holder, DeclaredParameter declared, SExprBase value, Environment scope)
    {
        if (value is not (ClosureValue or BuiltinFunction { Async: null })
            || HeldType(declared.Type, value) is not { } type || !AsksAnything(type, value))
            return value;

        // One that already has the type is not held to it again, so that recursion does not add up.
        var tested = CallSignature.IsTested(type);
        for (var other = HeldOf(value); other is not null; other = other.Earlier)
            if (other.Type.Equals(type) && (!tested || ReferenceEquals(other.Scope, scope)))
                return value;

        var contract = new Contract(this, type, holder, declared, scope, Unheld(value), HeldOf(value));
        return value switch
        {
            ClosureValue closure => closure with { Held = new(contract) },
            // These are told apart by which function they are.
            BuiltinFunction builtin when !ReferenceEquals(builtin, _apply) && !ReferenceEquals(builtin, _load) =>
                builtin with { Held = new(contract) },
            _ => value
        };
    }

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
        var asks = Contract.Asks(type.Result) || type.Rest is { } rest && Contract.Asks(rest);
        foreach (var parameter in type.Parameters) asks |= Contract.Asks(parameter);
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
        var bound = args;
        for (var contract = held; contract is not null; contract = contract.Earlier)
        {
            var type = contract.Type;
            var count = type.Parameters.Count;
            if (bound.Length < count || type.Rest is null && type.Keys is null && bound.Length > count)
                throw WrongHeldCount(contract, bound.Length, at);

            var checkedTo = type.Rest is null ? count : bound.Length;
            for (var i = 0; i < checkedTo; i++)
            {
                if (!Contract.Asks(i < count ? type.Parameters[i] : type.Rest!)) continue;
                var declared = contract.Parameter(i);
                if (!TryAdmit(contract.Holder, declared, bound[i], contract.Scope, at, out var converted))
                    throw WrongHeldArgument(contract, declared, i, bound[i], ExpressionAt(call, args.Length, i), at);
                if (ReferenceEquals(converted, bound[i])) continue;
                if (ReferenceEquals(bound, args)) bound = [.. args];
                bound[i] = converted;
            }
        }

        if (held.Original is ClosureValue function && (args.Length < function.Required
                || !function.TakesMore && args.Length > function.Required + function.OptionalCount))
            throw WrongHeldArity(held, function, args.Length, at);

        return bound;
    }

    // The earliest type is checked first, as it is the nearest to the function.
    private SExprBase CheckHeldResult(Contract held, SExprBase value, SourcePosition at)
    {
        if (held.Earlier is { } earlier) value = CheckHeldResult(earlier, value, at);
        return held.Result is { } result ? CheckHeldValue(held, result, value, at) : value;
    }

    private SExprBase CheckHeldValue(Contract held, DeclaredParameter result, SExprBase value, SourcePosition at)
    {
        if (!TryAdmit(held.Holder, result, value, held.Scope, at, out var bound))
            throw WrongHeldResult(held, result, value, at);
        return Hold(held.Holder, result with { Name = $"the result of {held.Subject}" }, bound, held.Scope);
    }

    private SExprBase CallHeld(Contract held, SExprBase[] args, SourcePosition at, List? call)
    {
        var admitted = AdmitHeld(held, args, call, at);
        return CheckHeldResult(held, CallBuiltin((BuiltinFunction)held.Original, admitted, at, call), at);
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
        BuiltinFunction builtin => builtin.Name,
        _ => "the function"
    };

    private static string Wanted(TypeExpr type) => Description(type)
        ?? (type is NamedType { Arguments.Count: 0, Name: var name } && name is not ("nil" or "Any")
            ? Inference.Article(name)
            : type.ToString());

    private static Label[] DeclaredHere(Contract held) =>
        held.Declared.At.IsKnown ? [new Label(held.Declared.At, $"{held.Subject} is declared here")] : [];

    private static EvalException WrongHeldArgument(Contract held, DeclaredParameter declared, int index,
        SExprBase given, SExprBase? written, SourcePosition at)
    {
        var position = written?.Position is { IsKnown: true } known ? known : at;
        var (shown, kind, expected, _) = Said(declared, given);
        return new EvalException(
            $"{held.Holder}: {held.Subject} takes {Wanted(declared.Type)} as argument {index + 1}, but was given {shown}, {kind}",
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
        var takes = held.Type.Parameters.Count;
        var least = held.Type.Rest is null && held.Type.Keys is null ? "" : "at least ";
        return new EvalException(
            $"{held.Holder}: {held.Subject} takes {least}{Arguments(takes)}, but was called with {count}", at)
        {
            Explain = _ => new Diagnostic("Wrong number of arguments")
            {
                Primary = new Label(default, $"{Arguments(count)} given"),
                Secondary = DeclaredHere(held),
                Text = $"{held.Holder} declares {held.Subject} as {held.Type}.",
                Hint = $"Call {held.Subject} with {least}{Arguments(takes)}, or change its declared type."
            }
        };
    }

    private static string ArgumentCount(int count) => count == 1 ? "1 argument" : $"{count} arguments";

    // Where the function that does not do as its type says is at fault: where it was passed in, or else where it is.
    private static SourcePosition AtFault(Contract held, SourcePosition at) =>
        held.Written.IsKnown ? held.Written
        : held.Original is ClosureValue { DefinedAt: { IsKnown: true } defined } ? defined
        : at;

    private static Label[] CalledHere(Contract held, SourcePosition at) =>
        at.IsKnown && AtFault(held, at) != at ? [new Label(at, $"{held.Subject} is called here"), .. DeclaredHere(held)] : DeclaredHere(held);

    private static EvalException WrongHeldArity(Contract held, ClosureValue function, int count, SourcePosition at)
    {
        var name = FunctionName(function);
        var takes = function.TakesMore || function.OptionalCount > 0
            ? $"at least {Arguments(function.Required)}" : Arguments(function.Required);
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
        var name = FunctionName(held.Original);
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
