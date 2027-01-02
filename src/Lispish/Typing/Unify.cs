namespace Lispish;

// What the types of a call say of one another: what each variable stands for, and how a type is said.
internal static class Unify
{
    private static readonly HashSet<string> WholeNames = ["Integer", "Byte", "Int16", "Int32", "Int64", "BigInteger"];

    private static readonly HashSet<string> NumberNames =
        [.. WholeNames, "Number", "Single", "Double", "Decimal", "Ratio"];

    public static bool IsNumber(string name) => NumberNames.Contains(name);

    public static bool HasVariables(TypeExpr type) => type switch
    {
        TypeVariable or MatchType => true,
        { Declared.Arguments.Count: > 0 } when type.Declared!.Arguments.Any(HasVariables) => true,
        NamedType n => n.Arguments.Any(HasVariables),
        UnionType u => u.Choices.Any(HasVariables),
        IntersectionType i => i.All.Any(HasVariables),
        TupleType t => t.Items.Any(HasVariables),
        ShapeType s => s.Entries.Any(e => HasVariables(e.Type)),
        FunctionType f => f.Parameters.Any(HasVariables) || HasVariables(f.Result),
        _ => false
    };

    /// <summary>The one type that both are of. Two that conflict give both, rather than an error.</summary>
    public static TypeExpr Join(TypeExpr a, TypeExpr b)
    {
        if (a.Equals(b)) return a;
        // Code that only throws adds nothing to what else could be given.
        if (a is NamedType { Name: "Nothing" }) return b;
        if (b is NamedType { Name: "Nothing" }) return a;
        if (a.Equals(TypeExpr.Any) || b.Equals(TypeExpr.Any)) return TypeExpr.Any;
        if (a is NamedType { Arguments.Count: 0 } x && b is NamedType { Arguments.Count: 0 } y
            && NumberNames.Contains(x.Name) && NumberNames.Contains(y.Name))
            return new NamedType(WholeNames.Contains(x.Name) && WholeNames.Contains(y.Name) ? "Integer" : "Number");
        // A server is no type, so pids of two servers are only pids.
        if (a is NamedType { Name: "Pid" } && b is NamedType { Name: "Pid" }) return new NamedType("Pid");
        // A map that nothing has been put in yet takes the keys and values of the other.
        if (a is NamedType { Name: "Map", Arguments: [var key, var value] }
            && b is NamedType { Name: "Map", Arguments: [var keyed, var held] }
            && (Unfilled(key, value) || Unfilled(keyed, held)))
            return new NamedType("Map", Join(key, keyed), Join(value, held));
        if (a is NamedType { Arguments: [var one] } list && b is NamedType { Arguments: [var other] } more && list.Name == more.Name
            // A queue has to match exactly, so no one queue stands for two of different items.
            && list.Name != QueueValue.TypeName)
            return new NamedType(list.Name, Join(one, other));
        if (a is NamedType { Name: "Seq" or "LazySeq", Arguments: [var lazy] }
            && b is NamedType { Name: "Seq" or "LazySeq", Arguments: [var walked] })
            return new NamedType("Seq", Join(lazy, walked));
        if (SumTypes.Join(a, b) is { } joined) return joined;
        var both = TypeSubstitution.Union(a, b);
        return both is UnionType { Choices.Count: > 3 } ? TypeExpr.Any : both;
    }

    private static bool Unfilled(TypeExpr key, TypeExpr value) =>
        key is NamedType { Name: "Nothing" } && value is NamedType { Name: "Nothing" };

    /// <summary>A type as an error says it: what is not known is left unsaid, and no variable is named.</summary>
    public static string Show(TypeExpr type)
    {
        var known = TypeSubstitution.Of(type, v =>
            v.Constraints is [var constraint, ..] ? new NamedType(constraint.Split('<')[0]) : TypeExpr.Any);
        return known switch
        {
            NamedType { Name: "List" or "Vector" or "Set" or "Seq" or "LazySeq" } list
                when list.Arguments.All(a => a.Equals(TypeExpr.Any)) =>
                list.Name switch { "Seq" => "a sequence", "LazySeq" => "a lazy sequence", _ => $"a {list.Name.ToLowerInvariant()}" },
            NamedType { Name: "Map", Arguments: [var key, var value] } when key.Equals(TypeExpr.Any) && value.Equals(TypeExpr.Any) =>
                "a map",
            // A type said in words is joined in words.
            UnionType { Choices: [var one, var nil] } when nil.Equals(TypeExpr.Nil) =>
                Show(one) is var said && said.StartsWith("a ", StringComparison.Ordinal) ? $"{said} or nil" : $"(or {said} nil)",
            _ => known.ToString()
        };
    }
}
