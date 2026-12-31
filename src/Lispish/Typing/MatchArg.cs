namespace Lispish;

// (match-arg parameter value Type ...), a result that the value of an argument picks.
internal sealed record MatchArg(string Parameter, IReadOnlyList<(SExprBase Value, TypeExpr Type)> Cases)
{
    public const string Word = "match-arg";

    public static TypeExpr Read(List list, Func<SExprBase, TypeExpr> read)
    {
        var rest = list.Rest.ToArray();
        if (rest.Length < 3 || rest.Length % 2 == 0 || rest[0] is not Symbol parameter
            || rest.Skip(1).Where((_, i) => i % 2 == 0).Any(value => !TypeSyntax.IsLiteral(value)))
            throw TypeSyntax.Wrong(list,
                "match-arg takes a parameter, then each value with the type it gives, as in (match-arg shape :list (List Int32) :count Int32).");

        var cases = new System.Collections.Generic.List<(SExprBase, TypeExpr)>();
        for (var i = 1; i < rest.Length; i += 2) cases.Add((rest[i], read(rest[i + 1])));
        var types = cases.Select(c => c.Item2).Distinct().ToArray();
        var any = types is [var one] ? one : new UnionType(types);
        return any.Matching(new MatchArg(parameter.Name, cases), list.ToSyntax());
    }

    /// <summary>The type for an argument of this value; <paramref name="all"/> where no case is for it.</summary>
    public TypeExpr For(TypeExpr all, SExprBase given) =>
        Cases.FirstOrDefault(c => c.Value.Equals(given)
            || given is DotNetObject { Value: Enum held } && c.Value is KeywordValue of && DotNet.SameMember(of.Name, held.ToString()))
            is { Type: { } type }
            ? type.Chosen($"{Parameter} is {given.ToSyntax()}")
            : all;

    private static bool IsOtherSpelling(SExprBase named, SExprBase given) =>
        named is KeywordValue of && given is KeywordValue written && DotNet.SameMember(of.Name, written.Name);

    /// <summary>The type that a call, as it is written, gets from the case its argument picks; null if it cannot be told.</summary>
    public TypeExpr? ResultOf(ClosureValue closure, TypeExpr all, List call) =>
        ArgumentOf(closure, call) is { } given && For(all, given) is { Because: not null } chosen ? chosen : null;

    /// <summary>The argument that a call, as it is written, gives the parameter, or its default; null if it cannot be told.</summary>
    private SExprBase? ArgumentOf(ClosureValue closure, List call)
    {
        var index = closure.Parameters.IndexOf(Parameter);
        if (index < 0) return null;
        var arguments = call.Rest.ToArray();
        SExprBase? given = null;
        if (closure.KeyCount > 0 && index >= closure.FirstKeyIndex)
        {
            for (var i = closure.Required + closure.OptionalCount; i + 1 < arguments.Length; i += 2)
                if (arguments[i] is KeywordValue keyword && keyword.Name == Parameter)
                    given = arguments[i + 1];
        }
        else if (index < arguments.Length) given = arguments[index];

        given ??= closure.Defaults.IsDefaultOrEmpty ? null : closure.Defaults[index];
        if (given is null || !TypeSyntax.IsLiteral(given)) return null;
        // For an enum, a keyword picks the case that names the same member.
        return closure.Types?.Each.FirstOrDefault(d => d?.Name == Parameter) is { } declared && Evaluator.TakesEnum(declared.Type)
            ? Cases.Select(c => c.Value).FirstOrDefault(v => IsOtherSpelling(v, given)) ?? given
            : given;
    }

    // A match-arg is the whole of a result, and nowhere else.
    public static void RequireResult(SExprBase written, bool isResult)
    {
        var within = isResult && written is List { IsEmpty: false, First: Symbol { Name: Word } } whole ? whole.Rest.ToArray() : new[] { written };
        if (within.FirstOrDefault(part => TypeSyntax.Holds(part, p => p is List { IsEmpty: false, First: Symbol { Name: Word } }))
            is { } found)
            throw TypeSyntax.Bad($"{Word} is the type of a function's result", found.Position, "this is not a function's result",
                "Write match-arg as the whole type after :returns, and here write (or A B).");
    }

    // That the parameter is one of the function's, and that the cases are its values.
    public void Check(SExprBase written, IReadOnlyList<string> parameters, TypeExpr? declared, string function)
    {
        var list = (List)written;
        if (!parameters.Contains(Parameter))
            throw TypeSyntax.Bad($"{Word}: {function} has no parameter {Parameter}", list.Rest.First.Position,
                "no parameter has this name",
                Suggest.DidYouMean(Suggest.Similar(Parameter, parameters).ToList())
                ?? "Name one of the function's parameters after match-arg.");

        if (declared is not ValuesType { Open: false } set) return;
        var cases = Cases.Select(c => c.Value).ToList();
        if (cases.FirstOrDefault(value => !set.Has(value)) is { } never)
            throw TypeSyntax.Bad($"{Word}: {Parameter} is never {never.ToSyntax()}", never.Position,
                $"{Parameter} has no such value",
                $"Its values are {Suggest.Join([.. set.Values.Select(v => v.Value.ToSyntax())], "and")}.");
        if (set.Values.Select(v => v.Value).FirstOrDefault(v => !cases.Any(c => c.Equals(v) || set.IsEnum && IsOtherSpelling(c, v))) is { } missing)
            throw TypeSyntax.Bad($"{Word}: no case says what {missing.ToSyntax()} gives", list.Position,
                $"there is no case for {missing.ToSyntax()}", $"Add {missing.ToSyntax()} and then the type it gives.");
    }
}
