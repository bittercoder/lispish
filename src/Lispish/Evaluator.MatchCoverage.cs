namespace Lispish;

public sealed partial class Evaluator
{
    // (%match-coverage clauses value) judges the clauses of a match, as %match-clauses gives them, by their patterns and,
    // where the value is a parameter, what it is declared. It gives nil, ("wrong" message) or ("incomplete" missing
    // patterns).
    private void DefineMatchCoverage() => DefineBuiltin("%match-coverage", args =>
    {
        var clauses = new System.Collections.Generic.List<CoverClause>();
        foreach (var clause in ((List)args[0]).Cast<List>())
        {
            var parts = clause.ToArray();
            var isElse = parts[0] is KeywordValue { Name: "else" };
            clauses.Add(new(isElse ? CoverPattern.Wild.Instance : CoverPatterns.Read(parts[0], (head, _) => HeadOfPattern(head)),
                parts[2] is List { IsEmpty: false }, isElse));
        }

        if (MatchShape.Wrong(clauses) is { } wrong)
        {
            var typed = clauses.SelectMany(c => c.Pattern.Alternated).OfType<CoverPattern.OfType>()
                .FirstOrDefault()?.Name;
            if (typed is null || !MatchShape.IsAbout(wrong, typed)
                || HiddenCase(typed, _expandingIn ?? _global) is not { } hidden)
                return new List([new StringValue("wrong"), new StringValue(wrong)]);
            return new List([
                new StringValue("wrong"), new StringValue($"{wrong} here, as {typed}? is not in scope"),
                new StringValue(hidden.HowToSee)
            ]);
        }
        TypeExpr? declared = null;
        if (args is [_, Symbol matched] && _expandingIn is { } scope)
        {
            declared = scope.DeclaredParameterType(matched.Name);
            _declaredAsked = new DeclaredAsked(matched.Name, declared);
        }

        var missing = MatchCoverage.Missing(clauses, MatchCoverage.Declared(declared, clauses) ?? CoverType.Unknown);
        return missing.Count == 0
            ? NilValue.Instance
            : new List([new StringValue("incomplete"), Strings(missing.Select(m => m.Said)), Strings(missing.Select(m => m.Pattern))]);

        static List Strings(IEnumerable<string> items) => new([.. items.Distinct().Select(i => new StringValue(i))]);
    });

    // (%pattern-refusal pattern) is whether a pattern that should be a type's is not. With the pattern as it was written
    // too, it refuses one that is not.
    private void DefinePatternRefusal() => DefineBuiltin("%pattern-refusal", args =>
    {
        if (PatternRefusal.Of((List)args[^1]) is not var (label, message, hint)) return Boolean(false);
        if (args.Count == 1) return Boolean(true);
        if (args[^1] is List { First: Symbol head } && HiddenCase(head.Name, _expandingIn ?? _global) is { } hidden)
        {
            label = $"{head.Name} is not read as a case, as {head.Name}? is not in scope";
            message = $"match: {label}";
            hint = hidden.HowToSee;
        }

        throw new EvalException(message, args[0].Position)
        {
            Explain = _ => new Diagnostic("Unknown pattern") { Primary = new Label(default, label), Hint = hint }
        };
    });

    // (%pattern-types name) is for a type pattern whose head .NET has no type of, but Lispish does, such as Integer or
    // one that deftype made. It gives the .NET types whose values the pattern takes, and nil for any other head.
    private void DefinePatternTypes() => DefineBuiltin("%pattern-types", args =>
    {
        if (args is not [Symbol head] || TypedByLispishOnly(head) is not { } type) return NilValue.Instance;
        // A protocol has no .NET types to list, so union-missing is given the protocol itself.
        if (type is DeclaredProtocol) return new List([new Symbol("list"), head]);
        return new List([new Symbol("list"), .. Carriers(type).Select(carrier =>
            (SExprBase)new List([new Symbol("typeof"), new Symbol(carrier.FullName!)]))]);
    });

    // The type of a name that .NET has no type of. A name that is no type is left for typeof to report, and one that the
    // program gave to a type wins over .NET's.
    private TypeExpr? TypedByLispishOnly(Symbol head)
    {
        var scope = _expandingIn ?? _global;
        return ValueWithoutRunning(head.Name, scope) is not TypeAliasValue
               && DotNet.TryFindType(ExpandTypeName(head, scope), out _)
            ? null
            : TypeWithoutRunning(head, scope);
    }

    // What a .NET union can hold that is of the type.
    internal static IEnumerable<Type> Carriers(TypeExpr type) => type switch
    {
        UnionType union => union.Choices.SelectMany(Carriers),
        NamedType { Name: "Integer" } => DotNet.WholeTypes,
        NamedType { Name: "Number" } => [.. DotNet.WholeTypes, typeof(float), typeof(double), typeof(decimal), typeof(RatioValue)],
        NamedType { Name: var name } when BuiltInType.All.TryGetValue(name, out var built) =>
            built.Carrier is { } carrier && carrier != typeof(void) ? [carrier] : [],
        NamedType { Name: var name } when DotNet.TryFindType(name, out var found) => [found],
        _ => []
    };

    // (%pattern-exact name) is .NET's name for a numeric type that Lispish names, so that a pattern of it converts
    // nothing, and nil for any other name.
    private void DefinePatternExact() => DefineBuiltin("%pattern-exact", args =>
        args is [Symbol { Name: "Byte" or "Int16" or "Int32" or "Int64" or "BigInteger" or "Single" or "Double" or "Decimal" } head]
        && TypedByLispishOnly(head) is NamedType { Name: var name } && BuiltInType.All[name].Carrier is { } carrier
            ? new Symbol(carrier.FullName!)
            : NilValue.Instance);

    // A case of a union whose constructor is in scope without its test, so that a pattern reads its name as a type's.
    private (string Union, string HowToSee)? HiddenCase(string name, Environment scope) =>
        FindRecord(new Symbol(name)) is null
        && ValueWithoutRunning(name, scope) is BuiltinFunction
        {
            Makes: { Retired: false, Use.Definition: { Kind: TypeDefKind.Sum } union } made
        }
            ? (union.Name, MatchShape.HowToSee(name, made.Name, made.Scope?.ModuleName))
            : null;

    // match has rewritten what it can, so a head that is no record's is a type's.
    private PatternHead HeadOfPattern(Symbol head)
    {
        if (FindRecord(head) is not { Retired: false } record) return new PatternHead.Named(new NamedType(head.Name));
        var use = record.Use ?? new TypeDefUse(TypeDef.Record(record.Scope?.ModuleName ?? "", record.Name,
            () => [.. record.Fields.Select(f => new TypeField(f, TypeExpr.Any))]), []);
        return new PatternHead.Case(use.Definition, record.Name);
    }
}
