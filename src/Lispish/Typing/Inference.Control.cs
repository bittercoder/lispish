namespace Lispish;

// The types that go through the forms of the language: what its control forms give, and what a test says of the name
// that it tests, in the code that runs only where it passed or failed.
internal sealed partial class Inference
{
    private enum Holds
    {
        Some,
        Nil,
        Is
    }

    private sealed record Fact(Holds Kind, TypeExpr? Type = null, bool Matched = false);

    private readonly Dictionary<Symbol, List<Fact>> _facts = new(ReferenceEqualityComparer.Instance);

    private static readonly TypeExpr Never = new NamedType("Nothing");

    public bool Strict { get; init; }

    // The names that set! writes to, of which a test says nothing for long.
    public IReadOnlySet<string> Reassigned { get; set; } = new HashSet<string>();

    // Records what the tests of a form say, for the names in its branches. Outer forms are to be given first.
    public void Narrow(List form)
    {
        if (form.First is not Symbol head || !source.IsLanguage(head)) return;
        var parts = form.ToArray();
        switch (head.Name)
        {
            case "if" when parts.Length > 2:
                Say(Facts(parts[1], true), parts[2]);
                if (parts.Length > 3) Say(Facts(parts[1], false), parts[3]);
                break;
            case "when" or "unless" when parts.Length > 2:
                foreach (var body in parts.Skip(2)) Say(Facts(parts[1], head.Name == "when"), body);
                break;
            case "and" or "or":
                for (var i = 1; i < parts.Length - 1; i++)
                    foreach (var later in parts.Skip(i + 1))
                        Say(Facts(parts[i], head.Name == "and"), later);
                break;
            case "cond":
                for (var i = 1; i + 1 < parts.Length; i += 2)
                {
                    Say(Facts(parts[i], true), parts[i + 1]);
                    foreach (var later in parts.Skip(i + 2)) Say(Facts(parts[i], false), later);
                }

                break;
            case "for" or "doseq" when parts.Length > 2 && BindingList.Items(parts[1]) is { } bindings:
                for (var i = 0; i + 1 < bindings.Count; i += 2)
                    if (bindings[i] is KeywordValue { Name: "when" })
                        foreach (var later in bindings.Skip(i + 2).Concat(parts.Skip(2)))
                            Say(Facts(bindings[i + 1], true), later);
                break;
            case "match" when parts.Length > 3 && parts[1] is Symbol tested:
                NarrowMatch(tested, MatchClauses(form));
                break;
        }
    }

    private void NarrowMatch(Symbol tested, List<MatchClause> clauses)
    {
        var notNil = false;
        foreach (var clause in clauses)
        {
            var facts = new List<(Symbol, Fact)>();
            if (RecordOf(clause.Pattern) is { } record) facts.Add((tested, new(Holds.Is, record)));
            else if (notNil) facts.Add((tested, new(Holds.Some)));
            if (clause.Guard is not null) Say(facts, clause.Guard);
            Say(facts, clause.Result);
            notNil |= clause is { Pattern: NilValue, Guard: null };
        }
    }

    private RecordStaticType? RecordOf(SExprBase pattern) =>
        pattern is List { IsEmpty: false, First: Symbol name } && source.CalleeOf(name) is Callable.Constructor made
            ? made.Record
            : null;

    internal sealed record MatchClause(SExprBase Pattern, SExprBase? Guard, SExprBase Result);

    // (match x pattern result pattern :when test result ...)
    internal static List<MatchClause> MatchClauses(List form)
    {
        var parts = form.ToArray();
        var clauses = new List<MatchClause>();
        for (var i = 2; i + 1 < parts.Length;)
        {
            var guarded = parts[i + 1] is KeywordValue { Name: "when" } && i + 3 < parts.Length;
            clauses.Add(new(parts[i], guarded ? parts[i + 2] : null, parts[i + (guarded ? 3 : 1)]));
            i += guarded ? 4 : 2;
        }

        return clauses;
    }

    // What holds of names where a test gave true, or false.
    private IEnumerable<(Symbol Name, Fact Fact)> Facts(SExprBase test, bool passed)
    {
        if (test is not List { IsEmpty: false, First: Symbol head } call || !source.IsLanguage(head) && RecordPredicate(head) is null)
            yield break;
        var arguments = call.Rest.ToArray();
        switch (head.Name)
        {
            case "some?" or "nil?" when arguments is [Symbol name]:
                yield return (name, new(passed == (head.Name == "some?") ? Holds.Some : Holds.Nil));
                break;
            case "matches?" when passed && arguments is [var type, Symbol name]:
                if (source.ReadType(type) is { } read) yield return (name, new(Holds.Is, read, Matched: true));
                break;
            case "not" when arguments is [var inner]:
                foreach (var fact in Facts(inner, !passed)) yield return fact;
                break;
            // All of an and passed where it did, and all of an or failed where it did.
            case "and" or "or" when passed == (head.Name == "and"):
                foreach (var part in arguments)
                    foreach (var fact in Facts(part, passed))
                        yield return fact;
                break;
            default:
                if (passed && arguments is [Symbol target] && RecordPredicate(head) is { } record)
                    yield return (target, new(Holds.Is, record));
                break;
        }
    }

    // (Order? x), where Order is a record.
    private RecordStaticType? RecordPredicate(Symbol head) =>
        head.Name.EndsWith('?') ? source.ReadType(new Symbol(head.Name[..^1])) as RecordStaticType : null;

    private void Say(IEnumerable<(Symbol Name, Fact Fact)> facts, SExprBase code)
    {
        foreach (var (name, fact) in facts)
            if (!Reassigned.Contains(name.Name))
                Mark(code, name, source.BindingOf(name), fact);
    }

    // Every writing in the code of the name that the test was of, and not of another by the same spelling.
    private void Mark(SExprBase code, Symbol tested, int? declaration, Fact fact)
    {
        switch (code)
        {
            case Symbol symbol when symbol.Name == tested.Name && source.BindingOf(symbol) == declaration:
                if (!_facts.TryGetValue(symbol, out var held)) _facts[symbol] = held = [];
                held.Add(fact);
                break;
            case List list:
                foreach (var item in list) Mark(item, tested, declaration, fact);
                break;
            case VectorValue vector:
                foreach (var item in vector.Items) Mark(item, tested, declaration, fact);
                break;
            case SetValue set:
                foreach (var item in set.Items) Mark(item, tested, declaration, fact);
                break;
            case MapValue map:
                foreach (var entry in map.Items)
                {
                    Mark(entry.Key, tested, declaration, fact);
                    Mark(entry.Value, tested, declaration, fact);
                }

                break;
        }
    }

    // What a name is where it is written, given what it is in general.
    public Inferred? Refine(Symbol name, Inferred? found)
    {
        if (!_facts.TryGetValue(name, out var facts)) return found;
        foreach (var fact in facts)
            found = fact.Kind switch
            {
                Holds.Nil => new(TypeExpr.Nil, found?.Why, found?.At ?? default),
                Holds.Some => found is null ? null : found with { Type = NotNil(found.Type) },
                _ when fact.Type!.Equals(TypeExpr.Any) => found,
                _ => new(fact.Type, found?.Why, found?.At ?? default) { Matched = fact.Matched }
            };
        return found;
    }

    public bool Narrows(Symbol name) => _facts.ContainsKey(name);

    // What a value is where it is known not to be nil.
    public Inferred Some(Inferred found) => found with { Type = NotNil(found.Type) };

    private static TypeExpr NotNil(TypeExpr type) =>
        type is UnionType union && union.Choices.Where(c => !c.Equals(TypeExpr.Nil)).ToArray() is { Length: > 0 } rest
            ? TypeSubstitution.Union(rest)
            : type;

    private Inferred? Joined(IEnumerable<SExprBase?> branches)
    {
        Inferred? joined = null;
        foreach (var branch in branches)
        {
            // A branch that is not written gives nil.
            if ((branch is null ? new(TypeExpr.Nil) : TypeOf(branch)) is not { } found) return null;
            joined = joined is null ? found : new(Unify.Join(joined.Type, found.Type));
        }

        return joined is null || joined.Type.Equals(TypeExpr.Any) ? null : joined;
    }

    private Inferred? Last(IReadOnlyList<SExprBase> body) => body.Count == 0 ? new(TypeExpr.Nil) : TypeOf(body[^1]);

    // Whether the head is a form that is typed here rather than by a signature, and what the call of it gives.
    private bool Form(string head, List call, out Inferred? result)
    {
        var parts = call.ToArray();
        result = null;
        switch (head)
        {
            case "if" when parts.Length > 2:
                result = Joined([parts[2], parts.Length > 3 ? parts[3] : null]);
                return true;
            case "when" or "unless" when parts.Length > 2:
                result = Joined([parts[^1], null]);
                return true;
            case "cond":
                var choices = new List<SExprBase?>();
                var covered = false;
                for (var i = 1; i + 1 < parts.Length; i += 2)
                {
                    choices.Add(parts[i + 1]);
                    covered |= parts[i] is KeywordValue { Name: "else" } or BooleanValue { Value: true };
                }

                if (!covered) choices.Add(null);
                result = Joined(choices);
                return true;
            case "do":
                result = Last(parts[1..]);
                return true;
            case "let" when parts.Length > 2:
                result = TypeOf(parts[^1]);
                return true;
            case "when-let" when parts.Length > 2:
                result = Joined([parts[^1], null]);
                return true;
            case "if-let" when parts.Length > 2:
                result = Joined([parts[2], parts.Length > 3 ? parts[3] : null]);
                return true;
            case "match" when parts.Length > 3:
                // Where no clause fits, it throws.
                result = Joined(MatchClauses(call).Select(c => c.Result));
                return true;
            case "try":
                var clauses = parts.Skip(1).Where(p => IsClause(p, "catch") || IsClause(p, "finally")).ToList();
                var body = parts.Skip(1).Except(clauses).ToArray();
                result = Joined(clauses.Where(c => IsClause(c, "catch")).Select(c => ((List)c).Last())
                    .Prepend(body.Length == 0 ? null : body[^1]));
                return true;
            case "??" when parts.Length > 1:
                result = TypeOf(parts[1]);
                foreach (var other in parts.Skip(2))
                    result = result is null || TypeOf(other) is not { } next
                        ? null
                        : new(Unify.Join(NotNil(result.Type), next.Type));
                return true;
            case "->" or "->>" when parts.Length > 1:
                result = TypeOf(Threaded(parts, last: head == "->>"));
                return true;
            case "for" when parts.Length > 2:
                result = new(new NamedType("Seq", TypeOf(parts[^1])?.Type ?? TypeExpr.Any));
                return true;
            // Only strict mode holds what expect checked to its type, as nothing else changes outside it.
            case "expect" when Strict && parts.Length == 3:
                result = source.ReadType(parts[1]) is { } expected ? new(expected) : null;
                return true;
            case "throw" or "raise-error":
                result = new(Never);
                return true;
            default:
                return false;
        }
    }

    private static bool IsClause(SExprBase part, string word) =>
        part is List { IsEmpty: false, First: Symbol head } && head.Name == word;

    // (-> x (f a) g) is (g (f x a)), with each part where it was written.
    private static SExprBase Threaded(SExprBase[] parts, bool last)
    {
        var threaded = parts[1];
        foreach (var step in parts.Skip(2))
            threaded = step is List { IsEmpty: false } call
                ? BindingList.Build(last ? [.. call, threaded] : [call.First, threaded, .. call.Rest], step.Position)
                : BindingList.Build([step, threaded], step.Position);
        return threaded;
    }

    // Binds the names that a pattern takes what it is given apart into.
    public void BindPattern(SExprBase pattern, Func<Inferred?> given, Action<Symbol, Func<Inferred?>> bind)
    {
        switch (pattern)
        {
            case Symbol { Name: not ("_" or "&") } name:
                bind(name, given);
                break;
            case VectorValue vector:
                // What follows :as is the whole of what is taken apart.
                for (var i = 0; i + 1 < vector.Items.Length; i++)
                    if (vector.Items[i] is KeywordValue { Name: "as" })
                        BindPattern(vector.Items[i + 1], given, bind);
                for (var i = 0; i < vector.Items.Length && vector.Items[i] is not (Symbol { Name: "&" } or KeywordValue); i++)
                {
                    var at = i;
                    BindPattern(vector.Items[i], () => given() is not { } whole ? null : ItemOf(whole, at), bind);
                }

                break;
            case List { IsEmpty: false, First: Symbol } record when RecordOf(record) is { } type:
                var parts = record.Rest.ToArray();
                for (var i = 0; i < parts.Length && i < type.Fields.Count; i++)
                {
                    var field = type.Fields[i];
                    BindPattern(parts[i], () => field.Type.Equals(TypeExpr.Any)
                        ? null
                        : new(field.Type, $"{type.Name}'s {field.Name} is declared {field.Type}", field.At), bind);
                }

                break;
        }
    }

    // The type of each item that walking a value gives, or of the item at a place.
    public static Inferred? ItemOf(Inferred whole, int at = 0) =>
        NotNil(whole.Type) is TupleType tuple
            ? at < tuple.Items.Count ? whole with { Type = tuple.Items[at] } : null
            : ItemsOf(whole.Type, "Seq") is { } item && !item.Equals(TypeExpr.Any) ? whole with { Type = item } : null;
}
