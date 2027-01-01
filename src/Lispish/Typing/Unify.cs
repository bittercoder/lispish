namespace Lispish;

// What the types of a call say of one another: what each variable stands for, whether a value of one type can ever be of
// another, and how a type is said.
internal static class Unify
{
    private static readonly HashSet<string> SequenceNames = ["List", "Vector", "Set", "LazySeq", "Array", "Seq"];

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
        if (a is NamedType { Arguments: [var one] } list && b is NamedType { Arguments: [var other] } more && list.Name == more.Name)
            return new NamedType(list.Name, Join(one, other));
        if (a is NamedType { Name: "Seq" or "LazySeq", Arguments: [var lazy] }
            && b is NamedType { Name: "Seq" or "LazySeq", Arguments: [var walked] })
            return new NamedType("Seq", Join(lazy, walked));
        if (SumTypes.Join(a, b) is { } joined) return joined;
        var both = TypeSubstitution.Union(a, b);
        return both is UnionType { Choices.Count: > 3 } ? TypeExpr.Any : both;
    }

    /// <summary>Whether no value of the one type can be of the other. Nothing is said where either is not known.</summary>
    public static bool Never(TypeExpr given, TypeExpr wanted)
    {
        if (given.Equals(TypeExpr.Any) || wanted.Equals(TypeExpr.Any) || given is TypeVariable or GenericType
            or NamedType { Name: "Nothing" })
            return false;
        if (SumTypes.Never(given, wanted) is { } instances) return instances;
        switch (given, wanted)
        {
            case (UnionType union, _):
                return union.Choices.All(c => Never(c, wanted));
            case (_, UnionType union):
                return union.Choices.All(c => Never(given, c));
            case (BoundedType bounded, _):
                return Never(bounded.Type, wanted);
            case (WhereType where, _):
                return Never(where.Type, wanted);
            case (_, BoundedType bounded):
                return Never(given, bounded.Type);
            case (_, WhereType where):
                return Never(given, where.Type);
            case (ValuesType, _) or (_, ValuesType):
                return false;
            case (_, TypeVariable variable):
                // Only what .NET is given as it is says which interfaces it has.
                return given is NamedType { Arguments.Count: 0 } plain && IsPlain(plain.Name)
                    && BuiltInType.All.GetValueOrDefault(plain.Name)?.Carrier is { } held
                    && variable.Constraints.Any(c => !TypeRules.Meets(held, c));
            case (NamedType { Name: "nil" }, FunctionType):
                return true;
            case (NamedType named, FunctionType):
                return IsPlain(named.Name) && named.Name is not ("Keyword" or "Symbol" or "Function" or "Map" or "Set" or "Vector");
            case (RecordStaticType, FunctionType):
                return false;
            case (RecordStaticType record, RecordStaticType second):
                return record.Name != second.Name
                    || record.Module.Length > 0 && second.Module.Length > 0 && record.Module != second.Module;
            case (RecordStaticType record, DeclaredType declared):
                return declared.Record is { } own && own.Name != record.Name;
            case (RecordStaticType, NamedType named):
                return IsPlain(named.Name) && named.Name is not ("Map" or "Seq");
            case (NamedType named, RecordStaticType):
                return IsPlain(named.Name);
            case (NamedType from, NamedType to):
                return NeverNamed(from, to);
            default:
                return false;
        }
    }

    // The values that are handles to something, which nothing converts.
    internal static readonly HashSet<string> HandleNames = ["Agent", "Atom", "Chan", "Pid", "Ref", "TRef"];

    // A built-in type that says what its values are.
    private static bool IsPlain(string name) =>
        name is not ("Any" or "Object" or "Seq") && BuiltInType.All.ContainsKey(name);

    private static bool NeverNamed(NamedType given, NamedType wanted)
    {
        if (wanted.Name == "Seq")
        {
            if (given.Name is "nil" or "String" or "Map") return false;
            if (SequenceNames.Contains(given.Name)) return NeverItems(given, wanted);
            return IsPlain(given.Name);
        }

        if (given.Name == wanted.Name && FrameSchema.Of(given) is { } held && FrameSchema.Of(wanted) is { } asked)
            return FrameSchema.Never(held, asked);
        if (given.Name == wanted.Name) return NeverItems(given, wanted);
        // What a sequence function gives is no single value.
        if (given.Name == "Seq") return IsPlain(wanted.Name) && !SequenceNames.Contains(wanted.Name) && wanted.Name != "nil";
        if (!IsPlain(given.Name) || !IsPlain(wanted.Name)) return false;
        if (HandleNames.Contains(given.Name) && wanted.Name != "Function") return true;
        // What one kind of collection holds does not make it another kind.
        if (given.Arguments.Count > 0 || wanted.Arguments.Count > 0)
            (given, wanted) = (new NamedType(given.Name), new NamedType(wanted.Name));
        if (NumberNames.Contains(given.Name) && wanted.Name is "String" or "Boolean" or "Keyword" or "List" or "Vector" or "Set" or "Map")
            return true;
        return Evaluator.NeverFits(given, wanted);
    }

    private static bool NeverItems(NamedType given, NamedType wanted) =>
        given.Arguments.Count == wanted.Arguments.Count && given.Arguments.Zip(wanted.Arguments).Any(p => Never(p.First, p.Second));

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
