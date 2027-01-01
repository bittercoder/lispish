namespace Lispish;

// (match-type T [E] pattern result ... _ result): the result of the first pattern that the type fits. It stands as
// written while the type is a variable, and is worked out once the variable is filled.
internal sealed class MatchType : TypeExpr
{
    public const string Word = "match-type";

    private readonly IReadOnlyList<string> _variables;
    private readonly IReadOnlyList<(TypeExpr Pattern, TypeExpr Result)> _cases;
    private readonly TypeExpr _otherwise;

    private MatchType(TypeExpr subject, IReadOnlyList<string> variables,
        IReadOnlyList<(TypeExpr Pattern, TypeExpr Result)> cases, TypeExpr otherwise) =>
        (Subject, _variables, _cases, _otherwise) = (subject, variables, cases, otherwise);

    public TypeExpr Subject { get; }

    private protected override bool SameParts(TypeExpr other) => other is MatchType match && Subject.Equals(match.Subject)
        && _variables.SequenceEqual(match._variables) && _cases.SequenceEqual(match._cases)
        && _otherwise.Equals(match._otherwise);

    private protected override int Hash() => HashCode.Combine(Subject, _otherwise);

    private protected override string Spelled() => Applied(Word,
    [
        Subject, $"[{string.Join(' ', _variables)}]", .. _cases.Select(c => $"{c.Pattern} {c.Result}"), $"_ {_otherwise}"
    ]);

    /// <param name="read">Reads a type in which the variables given stand for what a pattern fills.</param>
    public static TypeExpr Read(List list, Func<SExprBase, IReadOnlyList<string>, TypeExpr> read)
    {
        const string Example = "as in (match-type T [E] (List E) E _ T).";
        var rest = list.Rest.ToArray();
        if (rest.Length < 4 || rest.Length % 2 != 0 || BindingList.Items(rest[1]) is not { } named || named.Any(n => n is not Symbol))
            throw TypeSyntax.Wrong(list,
                $"match-type takes a type, the variables of its patterns, and then each pattern with its result, {Example}");
        if (rest[^2] is not Symbol { Name: "_" })
            throw TypeSyntax.Bad("match-type ends with _, so that there is always an answer", list.Position,
                "no _ case comes last", $"End it with _ and the result for any other type, {Example}");

        var variables = named.Select(n => ((Symbol)n).Name).ToList();
        var cases = new System.Collections.Generic.List<(TypeExpr, TypeExpr)>();
        for (var i = 2; i < rest.Length - 2; i += 2)
        {
            if (rest[i] is Symbol { Name: "_" })
                throw TypeSyntax.Bad("match-type: _ comes last, as it fits every type", rest[i].Position,
                    "no case after this can be reached", "Move _ and its result to the end.");
            cases.Add((read(rest[i], variables), read(rest[i + 1], variables)));
        }

        var type = new MatchType(read(rest[0], []), variables, cases, read(rest[^1], []));
        return type.Subject is TypeVariable ? type : type.Reduce(type.Subject);
    }

    public TypeExpr Substitute(Func<TypeVariable, TypeExpr?> bound)
    {
        // Each member of a union is asked by itself, and the variable stands for it in the result.
        if (Subject is TypeVariable subject && bound(subject) is UnionType union)
            return TypeSubstitution.Union([.. union.Choices.Select(member =>
                Substitute(v => v.Name == subject.Name ? member : bound(v)))]);

        TypeExpr Outer(TypeExpr type) =>
            TypeSubstitution.Of(type, v => _variables.Contains(v.Name) ? null : bound(v));
        var replaced = new MatchType(Outer(Subject), _variables,
            [.. _cases.Select(c => (Outer(c.Pattern), Outer(c.Result)))], Outer(_otherwise));
        return replaced.Subject is TypeVariable ? replaced : replaced.Reduce(replaced.Subject);
    }

    private TypeExpr Reduce(TypeExpr subject)
    {
        if (subject is UnionType union) return TypeSubstitution.Union([.. union.Choices.Select(Reduce)]);
        // Nothing is known of it, so nothing is known of the answer.
        if (subject.Equals(Any)) return Any;

        foreach (var (pattern, result) in _cases)
        {
            var filled = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
            if (Fits(pattern, subject, filled))
                return TypeSubstitution.Of(result, v => filled.GetValueOrDefault(v.Name))
                    .Chosen($"{subject} fits {pattern}");
        }

        return _otherwise.Chosen($"{subject} fits no pattern before _");
    }

    private bool Fits(TypeExpr pattern, TypeExpr given, Dictionary<string, TypeExpr> filled)
    {
        switch (pattern)
        {
            case TypeVariable variable when _variables.Contains(variable.Name):
                return filled.TryAdd(variable.Name, given) || filled[variable.Name].Equals(given);
            case NamedType { Arguments.Count: > 0 } wanted:
                return given is NamedType held && held.Arguments.Count == wanted.Arguments.Count
                    && (held.Name == wanted.Name || wanted.Name == "Seq" && TypeRules.Sequences.Contains(held.Name))
                    && wanted.Arguments.Zip(held.Arguments).All(p => Fits(p.First, p.Second, filled));
            case TupleType tuple:
                return given is TupleType other && other.Items.Count == tuple.Items.Count
                    && tuple.Items.Zip(other.Items).All(p => Fits(p.First, p.Second, filled));
            case ShapeType shape:
                return ComputedTypes.ShapeOf(given) is { } has && shape.Entries.All(e =>
                    has.Entries.FirstOrDefault(h => h.Key == e.Key) is { } entry && Fits(e.Type, entry.Type, filled));
            case FunctionType function:
                return given is FunctionType made && made.Parameters.Count == function.Parameters.Count
                    && function.Parameters.Zip(made.Parameters).All(p => Fits(p.First, p.Second, filled))
                    && Fits(function.Result, made.Result, filled);
            case UnionType union:
                return union.Choices.Any(choice => Fits(choice, given, filled));
            default:
                return Relations.Fits(given, pattern);
        }
    }
}
