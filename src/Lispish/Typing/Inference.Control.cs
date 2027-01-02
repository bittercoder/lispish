namespace Lispish;

// The types that go through the forms of the language: what its control forms give, and what a test says of the name
// that it tests, in the code that runs only where it passed or failed.
internal sealed partial class Inference
{
    private static readonly TypeExpr Never = new NamedType("Nothing");

    // Whether (expect Any x) makes x a value of a known type rather than an unknown one.
    public bool TakesExpectedAny { get; init; }

    // Whether a name is one that set! writes to, of which a test says nothing for long.
    public Func<Symbol, bool> IsAssigned { get; set; } = static _ => false;

    // Records what the tests of a form say, for the names in its branches. Outer forms are to be given first.
    public void Narrow(List form)
    {
        if (form.First is not Symbol head || !source.IsLanguage(head)) return;
        var parts = form.ToArray();
        // What follows a guard runs only where it let through, unless the form runs just some of its parts.
        var inSequence = head.Name is "if" or "if-let" or "if-some" or "cond" or "condp" or "case" or "match" or "receive"
            ? Math.Min(2, parts.Length)
            : parts.Length;
        for (var i = 1; i < inSequence; i++)
            foreach (var (test, held) in Passed(parts[i]))
                Say(test, held,
                    parts.Skip(i + 1).Where(p => p is not List { IsEmpty: false, First: Symbol { Name: "catch" or "finally" } }));

        switch (head.Name)
        {
            case "check-on-error" when parts.Length == 5:
                Say(parts[2], true, parts[4]);
                break;
            case "if" when parts.Length > 2:
                Say(parts[1], true, parts[2]);
                if (parts.Length > 3) Say(parts[1], false, parts[3]);
                break;
            case "when" or "unless" when parts.Length > 2:
                Say(parts[1], head.Name == "when", parts.Skip(2));
                break;
            case "and" or "or":
                for (var i = 1; i < parts.Length - 1; i++)
                    Say(parts[i], head.Name == "and", parts.Skip(i + 1));
                break;
            case "cond":
                for (var i = 1; i + 1 < parts.Length; i += 2)
                {
                    Say(parts[i], true, parts[i + 1]);
                    Say(parts[i], false, parts.Skip(i + 2));
                }

                break;
            case "case" when parts.Length > 3 && Tested(parts[1]) is var (name, key):
                NarrowCase(name, key, parts);
                break;
            case "match" when parts.Length > 3:
                NarrowClauses(parts[1] as Symbol, MatchClauses(form));
                break;
            case "receive":
                NarrowClauses(null, MatchClauses(form, 1));
                break;
        }
    }

    // What a guard among the top-level forms of a file says of the forms after it.
    public void NarrowTopLevel(IReadOnlyList<SExprBase> forms)
    {
        for (var i = 0; i < forms.Count; i++)
        {
            foreach (var (test, held) in Passed(forms[i]))
                Say(test, held, forms.Skip(i + 1));
        }
    }

    // The parts of a call of the language's own by this name; null if the code is no such call.
    private SExprBase[]? Called(SExprBase code, string name) =>
        code is List { IsEmpty: false, First: Symbol head } call && head.Name == name && source.IsLanguage(head)
            ? call.ToArray()
            : null;

    // The tests of a check-arg, of a when, unless or if that never returns one way, or of a cond, and what each gave
    // wherever what follows it runs.
    private IEnumerable<(SExprBase Test, bool Held)> Passed(SExprBase code)
    {
        if (Called(code, "check-arg") is { Length: >= 3 } check) return [(check[2], true)];
        if (Called(code, "when") is { Length: > 2 } when && Throws(when[^1])) return [(when[1], false)];
        if (Called(code, "unless") is { Length: > 2 } unless && Throws(unless[^1])) return [(unless[1], true)];
        if (Called(code, "cond") is { Length: > 2 } cond) return PassedCond(cond);
        if (Called(code, "if") is not { Length: > 2 } branch) return [];
        if (Throws(branch[2])) return [(branch[1], false)];
        return branch.Length > 3 && Throws(branch[3]) ? [(branch[1], true)] : [];
    }

    // The tests before the first clause that returns all failed. Where it is the only one, and some clause is always
    // taken, its own test passed.
    private IEnumerable<(SExprBase Test, bool Held)> PassedCond(SExprBase[] parts)
    {
        var clauses = (parts.Length - 1) / 2;
        var returning = Enumerable.Range(0, clauses).Where(i => !Throws(parts[2 * i + 2])).ToList();
        var first = returning.Count > 0 ? returning[0] : clauses;
        for (var i = 0; i < first; i++) yield return (parts[2 * i + 1], false);
        if (returning.Count == 1
            && Enumerable.Range(0, clauses).Any(i => IsCatchAll(parts[2 * i + 1])))
            yield return (parts[2 * first + 1], true);
    }

    private static bool IsCatchAll(SExprBase test) => test is KeywordValue { Name: "else" } or BooleanValue { Value: true };

    private bool Throws(SExprBase code) =>
        Called(code, "throw") is not null || Called(code, "raise-error") is not null
        || Called(code, "do") is { Length: > 1 } body && Throws(body[^1])
        || code is List { IsEmpty: false, First: Symbol head } && source.CalleeOf(head) switch
        {
            Callable.Program { Closure: { IsAsync: false, Returns: { } returns } } => returns.Type.Equals(Never),
            Callable.Library { Signature: { IsAwaited: false, Result: { } result } } => result.Equals(Never),
            _ => false
        };

    // Each result of a case is reached by the values before it, and the default by none of any.
    private void NarrowCase(Symbol tested, string? key, SExprBase[] parts)
    {
        var earlier = new System.Collections.Generic.List<(Symbol, Fact)>();
        var i = 2;
        for (; i + 1 < parts.Length; i += 2)
        {
            var values = parts[i] is List group ? group.ToArray() : [parts[i]];
            // What is not written out is a symbol or a collection, which says nothing of a type.
            if (!values.All(v => v is NilValue || TypeSyntax.IsLiteral(v))) continue;
            var ways = values.Select(v => (IReadOnlyList<Fact>)[Compared(v, equal: true, key)]).ToList();
            Say([(tested, ways is [[var only]] ? only : new Fact(Holds.Either, Ways: ways) { Key = key })], null, parts[i + 1]);
            earlier.AddRange(values.Select(v => (tested, Compared(v, equal: false, key))));
        }

        if (i < parts.Length) Say(earlier, null, parts[i]);

    }

    // The tested name is null where a clause is given no name, as in receive.
    private void NarrowClauses(Symbol? tested, List<MatchClause> clauses)
    {
        for (var i = 0; i < clauses.Count; i++)
        {
            var clause = clauses[i];
            var facts = new System.Collections.Generic.List<(Symbol, Fact)>();
            if (tested is not null)
            {
                facts.AddRange(clauses.Take(i).SelectMany(Taken).Select(f => (tested, f)));
                if (Fitted(clause.Pattern) is { } fitted) facts.Add((tested, fitted));
            }

            if (clause.Guard is null) Say(facts, null, clause.Result);
            else
            {
                Say(facts, null, clause.Guard, clause.Result);
                Say(clause.Guard, true, clause.Result);
            }
        }
    }

    private DeclaredType? RecordOf(SExprBase pattern) =>
        pattern is List { IsEmpty: false, First: Symbol name } && source.CalleeOf(name) is Callable.Constructor made
            ? made.Record
            : null;

    internal sealed record MatchClause(SExprBase Pattern, SExprBase? Guard, SExprBase Result);

    // (match x pattern result pattern :when test result ...), and receive, which has no x.
    internal static List<MatchClause> MatchClauses(List form, int first = 2)
    {
        var parts = form.ToArray();
        var clauses = new List<MatchClause>();
        for (var i = first; i + 1 < parts.Length;)
        {
            var guarded = parts[i + 1] is KeywordValue { Name: "when" } && i + 3 < parts.Length;
            clauses.Add(new(parts[i], guarded ? parts[i + 2] : null, parts[i + (guarded ? 3 : 1)]));
            i += guarded ? 4 : 2;
        }

        return clauses;
    }

    // What a receive gives: the result of the clause that fits, or else the last of the body of its after.
    private Inferred? Received(List call)
    {
        var timed = call.Count % 2 == 0 && call.Last() is List { IsEmpty: false, First: Symbol { Name: "after" } };
        var arms = timed ? BindingList.Build([.. call.SkipLast(1)], call.Position) : call;
        var results = MatchClauses(arms, 1).Select(c => (SExprBase?)c.Result);
        if (call.Last() is List after && timed) results = results.Append(after.Count > 2 ? after.Last() : NilValue.Instance);
        return Joined(results);
    }

    // Whether the part of a case at a place is a result: one that follows a value, or the default.
    internal static bool IsCaseResult(int at, int count) => at >= 2 && (at % 2 == 1 || at == count - 1);

    // What the task of a call gives, by what the async function declares.
    private Inferred? Awaited(Symbol called) =>
        source.CalleeOf(called) switch
        {
            Callable.Program { Closure: { IsAsync: true, TypeVariables.Count: 0, Returns: { Type.Spelling.Match: null } returns } }
                when !returns.Type.Equals(TypeExpr.Any) =>
                new(returns.Type, $"{called.Name} returns {Unify.Show(returns.Type)}", returns.At) { OwnChoices = true },
            // Only an async function of the program's can have a result to work out, and another file is read to ask.
            null or Callable.Program { Closure: { IsAsync: true, Returns: null } } => source.AwaitedOf(called),
            _ => null
        };

    // What a value is where it is known not to be nil.
    private static Inferred Some(Inferred found) => found with { Type = NotNil(found.Type) };

    private static TypeExpr NotNil(TypeExpr type) =>
        type is UnionType union && union.Choices.Where(c => !c.Equals(TypeExpr.Nil)).ToArray() is { Length: > 0 } rest
            ? TypeSubstitution.Union(rest)
            : type;

    private Inferred? Joined(IEnumerable<SExprBase?> branches)
    {
        Inferred? joined = null;
        var lookups = true;
        var each = new System.Collections.Generic.List<Inferred>();
        foreach (var branch in branches)
        {
            // A branch that is not written gives nil.
            if ((branch is null ? new(TypeExpr.Nil) : TypeOf(branch)) is not { } found) return null;
            lookups &= found.Lookup || !HoldsNil(found.Type);
            each.Add(found);
            joined = joined is null
                ? found
                : new(Unify.Join(joined.Type, found.Type))
                {
                    OwnChoices = HasOwnUnion(joined) || HasOwnUnion(found), Branched = joined.Branched || found.Branched
                };
        }

        if (joined is null || joined.Type.Equals(TypeExpr.Any)) return null;
        joined = FromBranches(joined, each);
        return lookups ? LookedUpNil(joined) : joined;
    }

    // A union that no one branch had is made by the program's own branches, unless a branch brought one that a library
    // gave. A Map and a (Map Any Any) are not two kinds of value.
    private static Inferred FromBranches(Inferred joined, IReadOnlyList<Inferred> branches) =>
        joined.Type is UnionType union
        && union.Choices.OfType<NamedType>().GroupBy(c => c.Name).All(same => same.Count() == 1)
        && !branches.Any(b => b.Type.Equals(joined.Type))
        && !branches.Any(b => b is { Type: UnionType, OwnChoices: false })
        // Every member of one that was declared is asked about, whatever is joined to it.
        && !branches.Any(b => b is { Type: UnionType, Stated: true })
            ? joined with { OwnChoices = true, Branched = true }
            : joined;

    private static bool HasOwnUnion(Inferred found) => found is { OwnChoices: true, Type: UnionType };

    private static bool HoldsNil(TypeExpr type) =>
        type.Equals(TypeExpr.Nil) || type is UnionType union && union.Choices.Contains(TypeExpr.Nil);

    // Where the only nil that a value can be is one that a lookup gave, it is spoken of as the lookup's.
    private static Inferred LookedUpNil(Inferred found) =>
        HoldsNil(found.Type) ? found with { LookedUp = found.Type } : found;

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
            case "cond":
                var choices = new List<SExprBase?>();
                var covered = false;
                for (var i = 1; i + 1 < parts.Length; i += 2)
                {
                    choices.Add(parts[i + 1]);
                    covered |= IsCatchAll(parts[i]);
                }

                if (!covered) choices.Add(null);
                result = Joined(choices);
                return true;
            case "check-on-error" when parts.Length == 5:
                result = TypeOf(parts[4]);
                return true;
            // What decides it is given back, so it is a Boolean only where every part is.
            case "and" or "or" when parts.Length > 1:
                var decided = parts.Skip(1).Select(TypeOf).ToList();
                result = decided.All(d => d is not null && (d.Type.Equals(Never) || d.Type.Equals(new NamedType("Boolean")))) ? new(new NamedType("Boolean")) : null;
                return true;
            // Only the types that are written say what it holds: what it starts with may change.
            case "mutable-dict":
                result = new(MadeDictionary(parts), "mutable-dict makes a dictionary");
                return true;
            case "quote" when parts.Length == 2:
                result = Quoted(parts[1]);
                return true;
            case "flow" or "pipeline" when parts.Length > 1:
                result = new(new NamedType("Map"), "a flow is a map");
                return true;
            case "do":
                result = Last(parts[1..]);
                return true;
            // Gives what its body ends in, once the transaction commits.
            case "dosync" when parts.Length > 1:
                // (dosync :isolation :snapshot body...) has an option before its body.
                result = Last([.. parts.Skip(parts[1] is KeywordValue { Name: "isolation" } ? 3 : 1)]);
                return true;
            // Gives what its body ends in, and then disposes of what it bound.
            case "using" when parts.Length > 1:
                result = Last(parts[2..]);
                return true;
            case "fstr":
                result = new(new NamedType("String"), "fstr gives a String");
                return true;
            case "fn" or "lambda" when parts.Length > 2:
                result = new(Fn(parts), "fn makes a function");
                return true;
            case "dosync-async" when parts.Length > 1:
                var committed = Last([.. parts.Skip(parts[1] is KeywordValue { Name: "isolation" } ? 3 : 1)]);
                result = new(new NamedType(TypeNames.Task, committed?.Type ?? TypeExpr.Any), "dosync-async gives a task");
                return true;
            // A value of the one interface or class that it is written as.
            case "reify" when parts.Length > 1:
                result = Reified(parts);
                return result is not null;
            case "let" when parts.Length > 2:
                result = TypeOf(parts[^1]);
                return true;
            case "match" when parts.Length > 3:
                // Where no clause fits, it throws.
                result = Joined(MatchClauses(call).Select(c => c.Result));
                return true;
            // Gives back what it was given to work on.
            case "doto" when parts.Length > 1:
                result = TypeOf(parts[1]);
                return result is not null;
            case "lazy-seq":
                result = new(new NamedType("LazySeq", TypeExpr.Any));
                return true;
            // It waits until a clause fits, or until the time of an after is up.
            case "receive" when parts.Length > 1:
                result = Received(call);
                return true;
            // Each value is data, and each result follows one. Where none is left over and none matches, it throws.
            case "case" when parts.Length > 2:
                result = Joined(parts.Where((_, i) => IsCaseResult(i, parts.Length)));
                return true;
            case "try":
                result = Joined(TryResults(parts));
                return true;
            case "??" when parts.Length > 1:
                result = TypeOf(parts[1]);
                foreach (var other in parts.Skip(2))
                {
                    // Only the last of them can give its nil.
                    if (result is null || TypeOf(other) is not { } next) return (result = null) is null;
                    var before = result;
                    // One that is always nil adds nothing.
                    result = new(result.Type.Equals(TypeExpr.Nil) ? next.Type : Unify.Join(NotNil(result.Type), next.Type))
                        { OwnChoices = HasOwnUnion(before) || HasOwnUnion(next), Branched = before.Branched || next.Branched };
                    result = FromBranches(result, [before, next]);
                    if (next.Lookup) result = LookedUpNil(result);
                }

                return true;
            // What the libraries say of a value without checking it.
            case "%assume" when parts.Length == 3:
                result = source.ReadType(parts[1], []) is { } assumed ? new(assumed, $"it is taken to be {assumed}") : null;
                return true;
            // A value that is cast to a number, or to what a defconversion leads to, is of the type, or the cast throws.
            case "cast" when parts.Length == 3:
                result = source.ReadType(parts[1], []) is { } cast
                         && (cast is NamedType number && Unify.IsNumber(number.Name)
                             || Conversions.LeadsTo(ImplicitConversion.NameOf(cast)))
                    ? new(cast, $"it is cast to {cast}", parts[1].Position)
                    : null;
                return result is not null;
            case "expect" when parts.Length == 3:
                result = source.ReadType(parts[1], []) is { } expected && (TakesExpectedAny || !expected.Equals(TypeExpr.Any))
                    ? new(expected, $"it is expected to be {expected}", parts[1].Position)
                    : null;
                return true;
            case "->" or "->>" when parts.Length > 1:
                result = TypeOf(Threaded(parts, last: head == "->>"));
                return true;
            case "loop" when parts.Length > 2:
                result = TypeOf(parts[^1]);
                return true;
            case "deref" when parts is [_, var target] && TypeOf(target) is { } cellOf && HeldBy(cellOf.Type) is { } item:
                result = cellOf with { Type = item, Why = $"{Said(target)} holds {Unify.Show(item)}" };
                return true;
            // Both give the graph that they define.
            case "flow" or "pipeline" when parts.Length > 2:
                // The library's own Flow, whatever the program calls by that name.
                result = source.GraphType is { } graph ? new(graph, $"{head} gives a Flow") : null;
                return true;
            case "await" when parts is [_, var task] && TypeOf(task) is { } held && HeldBy(held.Type, TypeNames.Task) is { } given:
                result = held with { Type = given, Why = $"{Said(task)} gives {Unify.Show(given)}" };
                return true;
            case "await" when parts is [_, List { IsEmpty: false, First: Symbol called } made]
                && (Awaited(called) ?? Replied(made)) is { } awaited:
                result = awaited;
                return true;
            // Each gives a list of maps that describe what was asked about.
            case "check" or "unknowns" or "strict-check" or "signature" or "explain":
                result = new(new NamedType("List", new NamedType("Map")));
                return true;
            // Its items are records of .NET's and of the program's types, which are not maps.
            case "types":
                result = new(new NamedType("List", TypeExpr.Any));
                return true;
            case "deref" when parts is [_, Symbol cell] && CellOf(cell) is { } held:
                result = held;
                return true;
            case "swap!" when parts.Length > 2:
                JudgeCellFunction(head, call);
                result = Swap(call);
                return result is not null;
            // Gives nil, which the signature says; what it writes is checked as a swap!'s is.
            case "commute!" when parts.Length > 2:
                JudgeCellFunction(head, call);
                Swap(call);
                return false;
            case "apply" when parts.Length > 2:
                result = Applied(parts[1], parts[2..]);
                return true;
            // What goes round again gives nothing of its own.
            case "throw" or "raise-error" or "recur":
                result = new(Never);
                return true;
            default:
                return false;
        }
    }

    // What a fn takes and gives, as far as it is written or can be worked out of its last expression.
    private TypeExpr Fn(SExprBase[] parts)
    {
        var function = new NamedType("Function");
        if (BindingList.Items(parts[1]) is not { } written) return function;
        var parameters = written.ToList();
        // Only parameters that are given by their place are counted by a (fn [...] ...) type.
        if (parameters.Any(Evaluator.IsMarker)) return function;
        var takes = parameters.Select(p => p is List annotated && TypeSyntax.IsAnnotated(annotated)
            ? source.ReadType(TypeSyntax.Split(annotated).Type, []) ?? TypeExpr.Any
            : TypeExpr.Any).ToList();
        var body = BindingList.Build([.. parts.Skip(2)], default);
        var gives = Evaluator.TakeReturns(ref body) is { } declared
            ? source.ReadType(declared, [])
            : TypeOf(parts[^1])?.Type;
        if (gives is null || gives.Equals(Never) || Unify.HasVariables(gives)) gives = TypeExpr.Any;
        return new FunctionType(takes, SumTypes.Widened(gives));
    }

    private Inferred? Reified(SExprBase[] parts)
    {
        var bases = parts.Skip(1).OfType<List>()
            .Where(c => c is { Count: > 0, First: KeywordValue { Name: "implements" or "extends" } }).ToList();
        if (bases is not [{ Count: > 1 } only] || only[1] is not Symbol written) return null;
        var type = source.ReadType(written, []);
        // What the program declares with definterface or defclass is read as Any, which any value is.
        if (type is null || type.Equals(TypeExpr.Any)) type = new ReifiedType(written.Name);
        return new(type, $"reify makes a {written.Name}");
    }

    private NamedType MadeDictionary(SExprBase[] parts)
    {
        if (DictionaryTypes.Written(parts) is var (key, value)
            && TypeWritten(key) is { } keys && TypeWritten(value) is { } values)
            return new(DictionaryTypes.Name, keys, values);
        return new(DictionaryTypes.Name);

        // A name that the program binds is an entry's key or value, not a type.
        TypeExpr? TypeWritten(Symbol written) => source.BindingOf(written) is not null ? null
            : BuiltInType.Named(written.Name) is not null && TypeNames.Carrying(written.Name) is null ? null
            : source.ReadType(written, []) is not { } type ? null
            : type is NamedType { Name: "Object" or "object" or "System.Object" } ? TypeExpr.Any
            : type;
    }

    // An agent is given back by a send to it, and the message by one to a process.
    private Inferred? Sent(TypeExpr to, SExprBase message)
    {
        Inferred? joined = null;
        foreach (var choice in to is UnionType union ? union.Choices : [to])
        {
            // A send to nil throws.
            if (choice.Equals(TypeExpr.Nil)) continue;
            var found = choice is NamedType { Name: "Agent" } ? new(choice)
                : choice is NamedType { Name: "Pid" }
                  || Relations.Fits(choice, new NamedType("Keyword")) ? TypeOf(message)
                : null;
            if (found is null) return null;
            joined = joined is null ? found : new(Unify.Join(joined.Type, found.Type));
        }

        return joined;
    }

    // What the body of a try ends in, null where it is empty, and what each catch ends in.
    private static IEnumerable<SExprBase?> TryResults(SExprBase[] parts) =>
        parts.Skip(1).Where(p => IsClause(p, "catch")).Select(c => (SExprBase?)((List)c).Last())
            .Prepend(parts.Skip(1).LastOrDefault(p => !IsClause(p, "catch") && !IsClause(p, "finally")));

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
    public void BindPattern(SExprBase pattern, Func<Inferred?> given, Action<Symbol, Func<Inferred?>> bind,
        bool matching = false)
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
                        BindPattern(vector.Items[i + 1], given, bind, matching);
                for (var i = 0; i < vector.Items.Length && vector.Items[i] is not (Symbol { Name: "&" } or KeywordValue); i++)
                {
                    var at = i;
                    BindPattern(vector.Items[i], () => given() is not { } whole ? null : matching ? ItemOf(whole, at) : ItemOrNil(whole, at),
                        bind, matching);
                }

                var rest = Array.FindIndex(vector.Items.ToArray(), item => item is Symbol { Name: "&" });
                if (rest >= 0 && rest + 1 < vector.Items.Length && vector.Items[rest + 1] is not MapValue)
                    BindPattern(vector.Items[rest + 1], Rest(given, matching), bind, matching);
                break;
            case MapValue map:
                BindMapPattern(map, given, bind, matching);
                break;
            case List { IsEmpty: false, First: Symbol { Name: "list" } } listed:
                var taken = listed.Rest.ToArray();
                var from = Array.FindIndex(taken, item => item is Symbol { Name: "&" });
                for (var i = 0; i < (from < 0 ? taken.Length : from); i++)
                {
                    var at = i;
                    BindPattern(taken[i], () => given() is not { } whole ? null : ItemOf(whole, at), bind, matching);
                }

                if (from >= 0 && from + 1 < taken.Length)
                    BindPattern(taken[from + 1], Rest(given, matching), bind, matching);
                break;
            case List { IsEmpty: false, First: Symbol } record when RecordOf(record) is { } type:
                var parts = record.Rest.ToArray();
                for (var i = 0; i < parts.Length && i < type.Fields.Count; i++)
                {
                    var field = type.Fields[i];
                    BindPattern(parts[i], () =>
                    {
                        var held = DeclaredIn(type, field, given() is { } subject ? ArgumentsIn(subject.Type, type) : []);
                        return held.Equals(TypeExpr.Any)
                            ? null
                            : new(held, $"{type.Name}'s {field.Name} is declared {held}", field.At) { OwnChoices = true };
                    }, bind, matching);
                }

                break;
            case List { IsEmpty: false, First: Symbol { Name: "and" } } all:
                foreach (var part in all.Rest) BindPattern(part, given, bind, matching);
                break;
            case List { IsEmpty: false, First: Symbol { Name: "or" } } any:
                BindAlternatives(any, given, bind, matching);
                break;
            // A type pattern binds a value of the type that it names, and each property that follows.
            case List { Count: >= 2, First: Symbol named } typed when TypeOfPattern(typed) is { } of:
                BindPattern(typed[1], () => new(of, $"the pattern takes {Article(Unify.Show(of))}"), bind, matching);
                if (PatternType(named) is not var (owner, dotNet)) break;
                for (var i = 2; i + 1 < typed.Count; i += 2)
                    if (typed[i] is KeywordValue property && PropertyTypeName(dotNet, property.Name) is { } held)
                        BindPattern(typed[i + 1], () => new(new NamedType(held), $"{owner}'s {property.Name} is a {held}"), bind, matching);
                break;
        }
    }

    // Every alternative of an or pattern binds the same names, and a name may hold what any of them gives it.
    private void BindAlternatives(List any, Func<Inferred?> given, Action<Symbol, Func<Inferred?>> bind, bool matching)
    {
        var bound = new System.Collections.Generic.List<(Symbol Name, Func<Inferred?> Type, int Alternative)>();
        var alternatives = any.Rest.ToArray();
        for (var i = 0; i < alternatives.Length; i++)
        {
            var at = i;
            BindPattern(alternatives[i], given, (name, type) => bound.Add((name, type, at)), matching);
        }

        foreach (var named in bound.GroupBy(b => b.Name.Name))
        {
            // Not every kind of pattern is followed, and what one that isn't gives the name is unknown.
            var followed = named.Select(b => b.Alternative).Distinct().Count() == alternatives.Length;
            var types = named.Select(b => b.Type).ToList();
            Inferred? Either()
            {
                if (!followed) return null;
                var each = types.Select(type => type()).ToList();
                if (each.Contains(null)) return null;
                var first = each[0]!;
                var joined = each.Skip(1).Aggregate(first.Type, (so, next) => Unify.Join(so, next!.Type));
                return joined.Equals(first.Type) ? first : new(joined) { OwnChoices = joined is UnionType };
            }

            foreach (var (name, _, _) in named) bind(name, Either);
        }
    }

    // What & takes is a sequence, whatever is not known of its items.
    // A match gives it a list, which may be empty; a binding gives nil where nothing is left.
    private static Func<Inferred?> Rest(Func<Inferred?> given, bool matching) =>
        () => (given() is { } whole ? RestOf(whole) : null) ?? new(matching
            ? new NamedType("List", TypeExpr.Any)
            : TypeSubstitution.Union(new NamedType("Seq", TypeExpr.Any), TypeExpr.Nil));

    // The type that a type pattern names: what it is called here, and the name that .NET has its properties under.
    // A built-in name is not read as a written type, which would advise on how it is spelled.
    private (string Name, string DotNet)? PatternType(Symbol head)
    {
        var name = head.Name == "double" ? "Double" : TypeSyntax.Canonical(head.Name);
        if (name != head.Name || BuiltInType.All.ContainsKey(head.Name)) return (name, head.Name);
        return source.DotNetTypeName(head) is { } full ? (full, full) : null;
    }

    // Only a type that a value can plainly fail to be is given: a number, a string, a character or a Boolean.
    private static string? PropertyTypeName(string head, string property)
    {
        if (!DotNet.TryFindWritten(head, out var type)) return null;
        var found = type.GetProperties().Where(p => p.Name == property && p.GetIndexParameters().Length == 0)
            .Select(p => p.PropertyType).Distinct().ToList();
        // Only a type whose values have that name in Lispish.
        return found is not [var held] ? null
            : held == typeof(int) || held == typeof(long) ? "Integer"
            : held == typeof(string) ? "String"
            : held == typeof(bool) ? "Boolean"
            : held == typeof(double) ? "Double"
            : held == typeof(decimal) ? "Decimal"
            : held == typeof(char) ? "Char"
            : null;
    }

    // A name at a place that a sequence may not reach is nil there.
    private static Inferred? ItemOrNil(Inferred whole, int at) =>
        ItemOf(whole, at) is not { } item ? null
            : at < whole.AtLeast ? item
            : LookedUpNil(item with { Type = TypeSubstitution.Union(item.Type, TypeExpr.Nil) });

    // The type of each item that walking a value gives, or of the item at a place.
    public static Inferred? ItemOf(Inferred whole, int at = 0) =>
        NotNil(whole.Type) is TupleType tuple
            ? at < tuple.Items.Count ? whole with { Type = tuple.Items[at] } : null
            : ItemsOf(whole.Type, "Seq") is { } item && !item.Equals(TypeExpr.Any)
                ? whole with { Type = item, Holding = (whole.ItemsAtLeast, item) }
                : null;
}
