namespace Lispish;

internal enum Variance { Unused, Covariant, Contravariant, Invariant }

// The instances of a sum: what a case makes, what widening gives, and how two of them compare.
internal static class SumTypes
{
    // The containers that nothing can write to, so what they hold varies as they do.
    private static readonly HashSet<string> Immutable = ["List", "Vector", "Set", "Seq", "LazySeq", "Map", "Task"];

    public static bool SameDefinition(TypeDef one, TypeDef other) => one.Name == other.Name && one.Module == other.Module;

    // The type as it is with other arguments, spelled with them.
    public static TypeExpr Applied(TypeExpr type, TypeDefUse use)
    {
        if (type is DeclaredType declared) return declared.WithArguments(use.Arguments).Declaring(use);
        if (use.Arguments.Count == 0) return type.Declaring(use);
        var written = type.ToString();
        var head = written.StartsWith('(') ? written[1..written.IndexOf(' ')] : written;
        return type.Declaring(use).Named($"({head} {string.Join(' ', use.Arguments)})");
    }

    /// <summary>The sum itself, applied to the arguments.</summary>
    public static TypeExpr Union(TypeDef definition, IReadOnlyList<TypeExpr> arguments) =>
        Applied(new NamedType(definition.Name), new(definition, arguments));

    // A declared type of one of the sum's fields, with its parameters filled in; Any for one that nothing is given for.
    public static TypeExpr Filled(TypeExpr field, TypeDef sum, IReadOnlyList<TypeExpr> arguments) =>
        TypeSubstitution.Of(field, v =>
        {
            for (var i = 0; i < sum.Parameters.Count && i < arguments.Count; i++)
                if (sum.Parameters[i] == v.Name)
                    return arguments[i];
            return TypeExpr.Any;
        });

    // What a name that is bound to a case is: a value of the union, which may be given another of its cases.
    public static TypeExpr Widened(TypeExpr type) => type switch
    {
        RecordStaticType { Declared: { CaseName: not null, Definition: { Kind: TypeDefKind.Sum, Cases.Count: > 1 } sum } use } =>
            Union(sum, use.Arguments),
        // Left as it is where nothing widens, which keeps the name that deftype gave it.
        UnionType union when union.Choices.Select(Widened).ToArray() is var wider
            && wider.Zip(union.Choices).Any(p => !ReferenceEquals(p.First, p.Second)) => TypeSubstitution.Union(wider),
        NamedType { Arguments: [var item], Declared: null } named when Widened(item) is var wider && !ReferenceEquals(wider, item) =>
            new NamedType(named.Name, wider),
        _ => type
    };

    // The one instance that both are of, or null where they are not of one sum.
    public static TypeExpr? Join(TypeExpr a, TypeExpr b)
    {
        if (a.Declared is not { Definition: { Kind: TypeDefKind.Sum } sum } one
            || b.Declared is not { } other || !SameDefinition(sum, other.Definition))
            return null;

        TypeExpr[] arguments = one.Arguments.Count == 0 || other.Arguments.Count == 0
            ? []
            : [.. one.Arguments.Zip(other.Arguments).Select((p, i) => Argument(sum.VarianceOf(i), p.First, p.Second))];
        return one.CaseName is { } name && name == other.CaseName
            ? Applied(a, one with { Arguments = arguments })
            : Union(sum, arguments);

        static TypeExpr Argument(Variance variance, TypeExpr a, TypeExpr b) =>
            a.Equals(b) || b is NamedType { Name: "Nothing" } ? a
            : a is NamedType { Name: "Nothing" } ? b
            : variance is Variance.Covariant or Variance.Unused ? Unify.Join(a, b)
            : TypeExpr.Any;
    }

    // What the parameters of a sum are in a value of one of its cases that is of an instance of the sum, or null where no
    // value of the case can be of it. A parameter that nothing says of is left out.
    public static Dictionary<string, TypeExpr>? Solve(TypeDef sum, TypeCase made, IReadOnlyList<TypeExpr> arguments)
    {
        var found = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
        if (made.As is null)
        {
            for (var i = 0; i < sum.Parameters.Count && i < arguments.Count; i++) found[sum.Parameters[i]] = arguments[i];
            return found;
        }

        return made.As.Declared is { } instance && !instance.Arguments.Zip(arguments).All(p => Fits(p.First, p.Second, found))
            ? null
            : found;
    }

    // Whether what a case says of an argument can be what is asked of it, noting what that makes each parameter.
    private static bool Fits(TypeExpr said, TypeExpr asked, Dictionary<string, TypeExpr> found)
    {
        // What is not known of the instance rules nothing out.
        if (asked.Equals(TypeExpr.Any) || asked is TypeVariable) return true;
        if (said is TypeVariable variable)
        {
            // One that is written twice is one type.
            if (found.TryGetValue(variable.Name, out var already) && Unify.Never(already, asked)) return false;
            if (!Unify.HasVariables(asked)) found[variable.Name] = asked;
            return true;
        }

        if (said.Declared is { Arguments.Count: > 0 } one && asked.Declared is { } other
            && SameDefinition(one.Definition, other.Definition))
            return one.Arguments.Zip(other.Arguments).All(p => Fits(p.First, p.Second, found));
        if (said is NamedType { Arguments.Count: > 0 } x && asked is NamedType { Arguments.Count: > 0 } y && x.Name == y.Name)
            return x.Arguments.Zip(y.Arguments).All(p => Fits(p.First, p.Second, found));
        return !Unify.Never(said, asked);
    }

    /// <summary>Whether a case of the sum can be of the instance.</summary>
    public static bool CanBe(TypeDef sum, TypeCase made, IReadOnlyList<TypeExpr> arguments) =>
        made.As is null || Solve(sum, made, arguments) is not null;

    /// <summary>Whether some case says which instance of the sum it makes.</summary>
    public static bool IsIndexed(TypeDef sum) => sum.Cases.Any(c => c.As is not null);

    // Whether no instance of the one can be of the other, or null where they are not two instances of one sum.
    public static bool? Never(TypeExpr given, TypeExpr wanted)
    {
        if (given.Declared is not { Definition: { Kind: TypeDefKind.Sum } sum, Arguments.Count: > 0 } one
            || wanted.Declared is not { Arguments.Count: > 0 } other || !SameDefinition(sum, other.Definition)
            || other.CaseName is not null && one.CaseName != other.CaseName)
            return null;

        return one.Arguments.Zip(other.Arguments).Select((p, i) => sum.VarianceOf(i) switch
        {
            Variance.Unused => false,
            Variance.Contravariant => Unify.Never(p.Second, p.First),
            _ => Unify.Never(p.First, p.Second)
        }).Any(never => never);
    }

    /// <summary>How an instance of the sum relates to another whose argument at the place is wider.</summary>
    public static Variance VarianceOf(this TypeDef definition, int parameter) =>
        VarianceOf(definition, parameter, []);

    private static Variance VarianceOf(TypeDef definition, int parameter, HashSet<(string, int)> asked)
    {
        // Each case that says what it makes says it of one instance, which is no other.
        if (IsIndexed(definition)) return Variance.Invariant;
        // A sum that holds itself adds nothing to what its other fields say.
        if (!asked.Add(($"{definition.Module}/{definition.Name}", parameter))) return Variance.Unused;
        var name = definition.Parameters[parameter];
        var found = Variance.Unused;

        void Visit(TypeExpr type, Variance position)
        {
            switch (type)
            {
                case TypeVariable variable when variable.Name == name:
                    found = found == Variance.Unused || found == position ? position : Variance.Invariant;
                    break;
                case { Declared: { Arguments.Count: > 0 } use }:
                    for (var i = 0; i < use.Arguments.Count; i++)
                    {
                        var inner = i < use.Definition.Parameters.Count
                            ? VarianceOf(use.Definition, i, asked)
                            : Variance.Invariant;
                        if (inner != Variance.Unused) Visit(use.Arguments[i], Composed(position, inner));
                    }

                    break;
                case NamedType named:
                    foreach (var argument in named.Arguments)
                        Visit(argument, Immutable.Contains(named.Name) ? position : Variance.Invariant);
                    break;
                case UnionType union:
                    foreach (var choice in union.Choices) Visit(choice, position);
                    break;
                case TupleType tuple:
                    foreach (var item in tuple.Items) Visit(item, position);
                    break;
                case ShapeType shape:
                    foreach (var entry in shape.Entries) Visit(entry.Type, position);
                    break;
                case FunctionType function:
                    foreach (var taken in function.Parameters) Visit(taken, Composed(position, Variance.Contravariant));
                    Visit(function.Result, position);
                    break;
            }
        }

        foreach (var field in definition.Cases.SelectMany(c => c.Fields)) Visit(field.Type, Variance.Covariant);
        asked.Remove(($"{definition.Module}/{definition.Name}", parameter));
        return found;

        static Variance Composed(Variance outer, Variance inner) =>
            outer == Variance.Invariant || inner == Variance.Invariant ? Variance.Invariant
            : outer == inner ? Variance.Covariant
            : Variance.Contravariant;
    }
}
