namespace Lispish;

// What a test says of the name that it tests, in the code that runs only where it passed, or only where it failed, and
// what that leaves of a type that lists what it can be.
internal sealed partial class Inference
{
    private enum Holds
    {
        Some,
        Nil,
        Is,
        IsNot,
        Equal,
        Differ,
        // That a value has a key, which says nothing of what is held by it.
        Has,
        // That a value passed a test which does not say what it is. A key that was thought to be missing is not.
        Found,
        // What one of several tests says, without telling which.
        Either
    }

    private sealed record Fact(Holds Kind, TypeExpr? Type = null, string? FoundBy = null, SExprBase? Value = null,
        IReadOnlyList<IReadOnlyList<Fact>>? Ways = null)
    {
        // Where what is tested is what a name holds by this key, rather than the name itself.
        public string? Key { get; init; }

        // Where the code that it is said of runs after what was tested may have been written to.
        public bool Stale { get; init; }
    }

    // By the writing of a name, or of a lookup such as (:k name).
    private readonly Dictionary<SExprBase, List<Fact>> _facts = new(ReferenceEqualityComparer.Instance);

    // The predicates of the built-in types, and whether one that holds says the type of a value that nothing else says.
    private static readonly Dictionary<string, (TypeExpr Type, bool Says)> Predicates = new(StringComparer.Ordinal)
    {
        ["number?"] = (new NamedType("Number"), true),
        ["integer?"] = (new NamedType("Integer"), true),
        ["string?"] = (new NamedType("String"), true),
        ["keyword?"] = (new NamedType("Keyword"), true),
        ["chan?"] = (new NamedType("Chan"), true),
        ["pid?"] = (new NamedType("Pid"), true),
        ["symbol?"] = (new NamedType("Symbol"), false),
        ["list?"] = (new NamedType("List"), false),
        ["vector?"] = (new NamedType("Vector"), true),
        ["hash-map?"] = (new NamedType("Map"), true),
        ["set?"] = (new NamedType("Set"), true),
        // The libraries' own test of what first and rest take.
        ["%seqable?"] = (TypeSubstitution.Union(new NamedType("Seq"), TypeExpr.Nil), true)
    };

    private static TypeExpr? Shared(TypeExpr proved) => proved switch
    {
        NamedType { Name: "List" } => new NamedType("Seq", TypeExpr.Any),
        NamedType { Name: "Map" } => new NamedType("Map", TypeExpr.Any, TypeExpr.Any),
        _ => null
    };

    // What holds of names where a test gave true, or false.
    private IEnumerable<(Symbol Name, Fact Fact)> Facts(SExprBase test, bool passed)
    {
        if (test is not List { IsEmpty: false, First: Symbol head } call) yield break;
        var language = source.IsLanguage(head);
        var arguments = call.Rest.ToArray();
        switch (language ? head.Name : null)
        {
            case "some?" or "nil?" when arguments is [var asked] && Tested(asked) is var (name, key):
                yield return (name, new(passed == (head.Name == "some?") ? Holds.Some : Holds.Nil) { Key = key });
                break;
            case "has?" when passed && arguments is [Symbol held, KeywordValue or StringValue]:
                yield return (held, new(Holds.Has) { Key = KeyOf(arguments[1]) });
                break;
            case "matches?" when arguments is [var type, var asked] && Tested(asked) is var (name, key):
                if (source.ReadType(type, []) is { } read)
                    yield return (name,
                        (passed ? new Fact(Holds.Is, Looked(read), FoundBy: "matches?") : new(Holds.IsNot, read)) with { Key = key });
                break;
            case "=" or "/=" or "!=" or "not=" when arguments is [var one, var other]:
                var (tested, value) = Tested(one) is { } first && TypeSyntax.IsLiteral(other) ? (first, other)
                    : Tested(other) is { } second && TypeSyntax.IsLiteral(one) ? (second, one)
                    : (default((Symbol Name, string? Key)), null);
                if (value is null)
                {
                    // The other side is worked out, and may be nil.
                    if (passed == (head.Name == "="))
                        foreach (var side in arguments)
                            if (LookupOf(side) is var (compared, otherKey))
                                yield return (compared, new(Holds.Found) { Key = otherKey });
                    break;
                }

                var equal = passed == (head.Name == "=");
                // A key that was thought to be missing holds something, if that is equal to a value.
                if (tested.Key is not null && value is not NilValue && equal)
                    yield return (tested.Name, new(Holds.Some) { Key = tested.Key });
                yield return (tested.Name, Compared(value, equal, tested.Key));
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
            case "and" or "or":
                foreach (var fact in AnyOf(arguments, passed)) yield return fact;
                break;
            default:
                if (arguments is not [var only] || Tested(only) is not var (target, keyed)) break;
                if (language && Predicates.TryGetValue(head.Name, out var built))
                    yield return (target, (passed
                        ? new Fact(Holds.Is, built.Type, Value: built.Says ? null : NilValue.Instance)
                        : new(Holds.IsNot, built.Type)) with { Key = keyed });
                else if (DeclaredPredicate(head) is { } declared)
                    yield return (target, new(passed ? Holds.Is : Holds.IsNot, declared) { Key = keyed });
                else
                    foreach (var fact in FactsOfBody(head, passed))
                        // Only what a name holds by one key is followed, not what is held below that.
                        if (keyed is null || fact.Key is null)
                            yield return (target, fact with { Key = fact.Key ?? keyed });
                break;
        }
    }

    // A lazy sequence passes a type test whatever it holds, so the test says nothing of the items of what may be one.
    private static TypeExpr Looked(TypeExpr type) => type switch
    {
        NamedType { Name: "LazySeq" or "Seq", Arguments.Count: 1 } sequence => new NamedType(sequence.Name, TypeExpr.Any),
        UnionType union => TypeSubstitution.Union([.. union.Choices.Select(Looked)]),
        _ => type
    };

    // What holds of a value that was found equal to one that is written out, or found not to be.
    private static Fact Compared(SExprBase value, bool equal, string? key) =>
        (value is NilValue
            ? new Fact(equal ? Holds.Nil : Holds.Some)
            : new Fact(equal ? Holds.Equal : Holds.Differ, Value: value)) with { Key = key };

    // The name that a test is of, and the key where it is of what the name holds by one.
    private (Symbol Name, string? Key)? Tested(SExprBase written) => written switch
    {
        Symbol name => (name, null),
        _ when LookupOf(written) is var (name, key) => (name, key),
        _ => null
    };

    // (:k name), (get name :k) or (get name "k"). A string key keeps its quotes, so that it is not a keyword's.
    private (Symbol Name, string Key)? LookupOf(SExprBase code)
    {
        if (code is not List { IsEmpty: false } call) return null;
        if (call is { Count: 2, First: KeywordValue key } && call[1] is Symbol target) return (target, key.Name);
        return call is { Count: 3, First: Symbol { Name: "get" } get } && source.IsLanguage(get)
               && call[1] is Symbol of && call[2] is KeywordValue or StringValue
            ? (of, KeyOf(call[2]))
            : null;
    }

    private static string KeyOf(SExprBase key) => key is KeywordValue keyword ? keyword.Name : key.ToSyntax();

    private readonly HashSet<string> _testsBeingRead = new(StringComparer.Ordinal);

    // A function of one parameter whose body is a test says of its argument what that test says of the parameter.
    private IEnumerable<Fact> FactsOfBody(Symbol head, bool passed)
    {
        // A predicate that calls itself says no more the second time round.
        if (source.TestOf(head) is not var (parameter, test) || !_testsBeingRead.Add(head.Name)) return [];
        var facts = Facts(test, passed).Where(f => f.Name.Name == parameter).Select(f => f.Fact).ToList();
        _testsBeingRead.Remove(head.Name);
        return facts;
    }

    // Where only some part of a test did as asked, what is said of a name by every part holds in one way or another.
    private IEnumerable<(Symbol Name, Fact Fact)> AnyOf(IReadOnlyList<SExprBase> parts, bool passed)
    {
        var said = parts.Select(part => Facts(part, passed)
            .ToLookup(f => (f.Name.Name, source.BindingOf(f.Name), f.Fact.Key))).ToList();
        if (said.Count == 0) yield break;
        foreach (var name in said[0])
            if (said.All(s => s.Contains(name.Key)))
                yield return (name.First().Name,
                    new(Holds.Either, Ways: [.. said.Select(s => s[name.Key].Select(f => f.Fact).ToList())]) { Key = name.Key.Key });
    }

    // (Order? x) or (ok? x), where Order is a record and ok a case of a union.
    private TypeExpr? DeclaredPredicate(Symbol head)
    {
        if (!head.Name.EndsWith('?') || source.IsRedefined(head) || source.ReadType(new Symbol(head.Name[..^1]), []) is not { } read) return null;
        var type = read is GenericType open ? open.Body : read;
        return type is DeclaredType { IsRecord: true } || type.Declared is { Definition.Kind: not TypeDefKind.Choice } ? type : null;
    }

    // Says what a test found of names, in code that runs in the order given once it gave this.
    private void Say(SExprBase test, bool passed, params IEnumerable<SExprBase> codes) =>
        Say(Facts(test, passed), test, codes);

    private void Say(IEnumerable<(Symbol Name, Fact Fact)> facts, SExprBase? test, params IEnumerable<SExprBase> codes)
    {
        foreach (var (name, fact) in facts)
        {
            if (IsAssigned(name)) continue;
            var walk = new Walk(name, source.BindingOf(name), fact);
            // What is written later in the test undoes what an earlier part of it found.
            walk.Stale = walk.CanOutdate && test is not null && Writes(test);
            foreach (var code in codes) Mark(code, walk);
        }
    }

    // One fact on its way through the code that it holds in.
    private sealed class Walk(Symbol tested, int? declaration, Fact fact)
    {
        public Symbol Tested => tested;
        public int? Declaration => declaration;
        public Fact Fact => fact;

        // What a name itself is, nil or not, or which value, no write changes.
        public bool CanOutdate => fact.Key is not null || fact.Kind is Holds.Is or Holds.IsNot or Holds.Either;

        // That what was tested may have been written to since.
        public bool Stale { get; set; }

        // That the name has been defined again.
        public bool Ended { get; set; }
    }

    // Every writing in the code of the name that the test was of, and not of another by the same spelling.
    private void Mark(SExprBase code, Walk walk)
    {
        if (walk.Ended) return;
        var (tested, fact) = (walk.Tested, walk.Fact);

        void Hold()
        {
            if (!_facts.TryGetValue(code, out var held)) _facts[code] = held = [];
            held.Add(walk.Stale ? fact with { Stale = true } : fact);
        }

        switch (code)
        {
            case Symbol symbol when fact.Key is null && symbol.Name == tested.Name && source.BindingOf(symbol) == walk.Declaration:
                Hold();
                break;
            case List list when fact.Key is not null && LookupOf(list) is var (name, key) && key == fact.Key
                                && name.Name == tested.Name && source.BindingOf(name) == walk.Declaration:
                Hold();
                break;
            case List list when Redefines(list, tested.Name, walk.Declaration):
                // Its value is worked out before the name holds it.
                foreach (var item in list.Rest.Skip(1)) Mark(item, walk);
                walk.Ended = true;
                break;
            case List list:
                var before = walk.Stale;
                var head = list is { IsEmpty: false, First: Symbol first } && source.IsLanguage(first) ? first.Name : "";
                // A function may be run at any time, and a loop comes round again after what it wrote.
                var later = head is "fn" or "lambda" || DefinitionHeads.IsDefn(Evaluator.Unprefixed(head));
                walk.Stale |= later || walk.CanOutdate && head is "loop" or "for" or "doseq" or "dotimes" or "while" && Writes(list);
                foreach (var item in list) Mark(item, walk);
                walk.Stale = later ? before || walk.CanOutdate && Writes(list)
                    : walk.Stale || walk.CanOutdate && CallWrites(list);
                break;
            case VectorValue vector:
                foreach (var item in vector.Items) Mark(item, walk);
                break;
            case SetValue set:
                foreach (var item in set.Items) Mark(item, walk);
                break;
            case MapValue map:
                foreach (var entry in map.Items)
                {
                    Mark(entry.Key, walk);
                    Mark(entry.Value, walk);
                }

                break;
        }
    }

    private bool Redefines(List form, string name, int? declaration) =>
        form is { Count: >= 3, First: Symbol head } && source.IsLanguage(head)
        && Evaluator.Unprefixed(head.Name) is var word && (DefinitionHeads.IsDefine(word) || DefinitionHeads.IsDefn(word))
        && (form[1] is List annotated && TypeSyntax.IsAnnotated(annotated) ? TypeSyntax.Split(annotated).Parameter : form[1])
            is Symbol defined
        && defined.Name == name
        // A definition inside a body makes a local, which is another name by the same spelling.
        && source.BindingOf(defined) == declaration;

    private bool Writes(SExprBase code) => code switch
    {
        // Data and written types are not run.
        List { IsEmpty: false, First: Symbol { Name: "quote" } } => false,
        List list when TypeSyntax.IsAnnotated(list) => false,
        List list => CallWrites(list) || list.Any(Writes),
        VectorValue vector => vector.Items.Any(Writes),
        SetValue set => set.Items.Any(Writes),
        MapValue map => map.Items.Any(e => Writes(e.Key) || Writes(e.Value)),
        _ => false
    };

    // Whether each function of the file that has been asked about writes, and those of the question being answered.
    private readonly Dictionary<string, bool> _writers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _writersBeingRead = new(StringComparer.Ordinal);
    private int _writersDepth;

    // The built-in functions that call what they are given.
    private static readonly HashSet<string> Calling = new(StringComparer.Ordinal)
    {
        "map", "mapcat", "mapv", "filter", "filterv", "remove", "reduce", "some", "every?", "any?", "take-while",
        "for-each", "%for-each", "apply", "sort-by", "group-by", "min-by", "max-by"
    };

    // Whether a call, itself and not its arguments, could change what something holds.
    private bool CallWrites(List call)
    {
        if (call.IsEmpty || TypeSyntax.IsAnnotated(call)) return false;
        // What is called may be what another call gives.
        if (call.First is not Symbol head) return call.First is List;
        // A function that is given to another is called by it.
        if (call.Rest.OfType<Symbol>().Any(given => source.DefinitionOf(given) is { } passed && DefinitionWrites(given, passed)))
            return true;
        if (source.IsLanguage(head))
            return head.Package is not null || head.Name.Contains('.') || Changes(head.Name)
                || Calling.Contains(head.Name) && call.Count > 1 && call[1] is Symbol function && MayChange(function);
        return MayWrite(head);
    }

    // A function that the file does not define could write, unless it only makes or tests a record.
    private bool MayWrite(Symbol function) =>
        source.DefinitionOf(function) is { } definition
            ? DefinitionWrites(function, definition)
            : source.CalleeOf(function) is not Callable.Constructor && DeclaredPredicate(function) is null;

    private static bool Changes(string builtIn) => builtIn.EndsWith('!') || EffectTable.Of(builtIn) == "effects";

    // Whether a function that is given by a name, and is not one that the file defines, could write.
    private bool MayChange(Symbol function) =>
        source.IsLanguage(function)
            ? function.Package is not null || Changes(function.Name)
            : MayWrite(function);

    private bool DefinitionWrites(Symbol name, List definition)
    {
        if (_writers.TryGetValue(name.Name, out var known)) return known;
        // One that is being read, or has been and does not write, adds nothing.
        if (!_writersBeingRead.Add(name.Name)) return false;
        _writersDepth++;
        var writes = definition.Skip(DefnLayout.BodyAt(definition)).Any(Writes);
        _writersDepth--;
        if (writes) _writers[name.Name] = true;
        // Only once the whole of a cycle has been read is it known that none of it writes.
        if (_writersDepth == 0)
        {
            if (!writes)
                foreach (var read in _writersBeingRead) _writers[read] = false;
            _writersBeingRead.Clear();
        }

        return writes;
    }

    // Whether a value of a type holds something that a write can change and matches? looks at.
    private static bool LooksInside(TypeExpr type) => type switch
    {
        NamedType { Name: "Atom" or "TRef" or DictionaryTypes.Name, Arguments.Count: > 0 } => true,
        NamedType named => named.Arguments.Any(LooksInside),
        UnionType union => union.Choices.Any(LooksInside),
        IntersectionType all => all.All.Any(LooksInside),
        TupleType tuple => tuple.Items.Any(LooksInside),
        ShapeType shape => shape.Entries.Any(e => LooksInside(e.Type)),
        _ => type.Declared?.Arguments.Any(LooksInside) == true
    };

    // Whether a write since the test may have undone what it found of a value.
    private static bool Outdated(Fact fact) => fact.Stale && fact.Kind switch
    {
        Holds.Is or Holds.IsNot => LooksInside(fact.Type!),
        Holds.Either => fact.Ways!.Any(way => way.Any(f => Outdated(f with { Stale = true }))),
        _ => false
    };

    // What a name is where it is written, given what it is in general.
    public Inferred? Refine(Symbol name, Inferred? found) =>
        _facts.TryGetValue(name, out var facts) ? Given(facts.Where(f => !Outdated(f)), found) : found;

    public bool Narrows(SExprBase written) => _facts.ContainsKey(written);

    // What a lookup gives where it is written. A key that is there holds nil only where its type says it may.
    private Inferred? RefineLookup(List call, Inferred? found)
    {
        if (!_facts.TryGetValue(call, out var marked)) return found;
        var target = LookupOf(call) is var (name, key) ? TypeOf(name) : null;
        // What is held by a key of anything but a value that can't change may be another by now.
        var facts = marked.Where(f => !Outdated(f) && (!f.Stale || target is not null && NeverChanges(target.Type))).ToList();
        if (LookupOf(call) is var (_, held) && target is not null)
        {
            if (facts.Any(f => f.Kind == Holds.Has)
                && Intersection.ShapeIn(TypeSubstitution.WithoutNil(target.Type)) is { } shape
                && shape.Entries.FirstOrDefault(e => e.Key == held) is { } entry && found is not null
                && NotNil(entry.Type) == entry.Type)
                found = Some(found);
            // A put! may change what a dictionary holds after the test, so only nil is followed there.
            if (DictionaryTypes.Of(target.Type) is not null)
                return Given(facts.Where(f => f.Kind is Holds.Has or Holds.Found or Holds.Some or Holds.Nil), found);
        }

        return Given(facts, found);
    }

    // A map, a shape, a record or a case of a union.
    private static bool NeverChanges(TypeExpr type)
    {
        var held = TypeSubstitution.WithoutNil(type);
        if (held is UnionType union) return union.Choices.All(NeverChanges);
        return held is NamedType { Name: "Map" } or DeclaredType { IsRecord: true }
            || Intersection.ShapeIn(held) is not null || held.Declared is { Definition.Kind: TypeDefKind.Sum };
    }

    private static bool IsNil(Inferred? found) => found?.Type.Equals(TypeExpr.Nil) == true;

    private Inferred? Given(IEnumerable<Fact> facts, Inferred? found) => facts.Aggregate(found, Given);

    private Inferred? Given(Inferred? found, Fact fact)
    {
        switch (fact.Kind)
        {
            case Holds.Has or Holds.Found:
                return IsNil(found) ? null : found;
            case Holds.Nil:
                return new(TypeExpr.Nil, found?.Why, found?.At ?? default);
            case Holds.Some:
                if (found is null) return null;
                // Code where a value that is nil passed this test never runs, so no use of the value there is wrong.
                return IsNil(found) ? found with { Type = new NamedType("Nothing") } : Some(found);
            case Holds.Is:
                if (fact.Type!.Equals(TypeExpr.Any)) return found;
                // What list? or hash-map? holds of may be of several types, but each is a sequence, or a map.
                if (fact.Value is not null && (found?.Type.Equals(TypeExpr.Any) ?? true) && Shared(fact.Type) is { } shared)
                    return new(shared, found?.Why, found?.At ?? default);
                // The members that are of the type say more than it does, such as what a union is applied to. One that may
                // be of it is kept: as the type that was tested for, where the test names one.
                if (found is not null && Passing(found.Type, fact, out var passing))
                    return found with { Type = passing, FoundBy = fact.FoundBy };
                // What is known to pass already may say more than the test. A predicate such as list? holds of values of
                // more than one type, so it says no type at all.
                if (found is not null && Members(found.Type).All(m => Within(m, fact.Type)) || fact.Value is not null)
                    return found;
                return new(Keeping(fact.Type, found?.Type), found?.Why, found?.At ?? default) { FoundBy = fact.FoundBy };
            case Holds.IsNot:
                if (found is not null && ClassConstraints.LeftBy(found.Type, fact.Type!) is { } left)
                    return found with { Type = left };
                return found is not null && Kept(found.Type, m => !Within(m, fact.Type!), out var others)
                    ? found with { Type = others }
                    : found;
            case Holds.Equal:
                if (found is null || !Kept(found.Type, m => CanHold(m, fact.Value!), out var holding)) holding = found?.Type;
                return holding switch
                {
                    ValuesType { Open: false } set when CanHold(set, fact.Value!) => found! with { Type = OneOf(set, v => Same(set, v, fact.Value!)) },
                    NamedType { Name: "Boolean" } when fact.Value is BooleanValue =>
                        found! with { Type = new ValuesType(false, new TypeValue(fact.Value)) },
                    null => null,
                    _ => found! with { Type = holding }
                };
            case Holds.Differ:
                return found is null ? null : found with { Type = Without(found.Type, fact.Value!) };
            default:
                var ways = fact.Ways!.Select(way => Given(way, found)).ToList();
                // A way that says nothing of the value leaves nothing said of it, whichever way was taken.
                if (ways.Any(w => w is null)) return null;
                if (ways.Any(w => ReferenceEquals(w, found))) return found;
                var either = ways.Select(w => w!.Type).Distinct().ToArray();
                return ways[0]! with { Type = TypeSubstitution.Union(either) };
        }
    }

    // What is found to be a case of a sum is applied as the sum was.
    private static TypeExpr Keeping(TypeExpr narrowed, TypeExpr? general) =>
        narrowed.Declared is { Arguments.Count: 0 } use && ArgumentsOf(general, use.Definition) is { Count: > 0 } arguments
            ? SumTypes.Applied(narrowed, use with { Arguments = arguments })
            : narrowed;

    // The types that a value of a type is of one of: the choices of an or, and the cases of a sum.
    private IEnumerable<TypeExpr> Members(TypeExpr type)
    {
        if (type is UnionType union) return union.Choices.SelectMany(Members);
        if (type.Declared is { CaseName: null, Definition: { Kind: TypeDefKind.Sum, Cases.Count: > 0 } sum } use)
            return sum.Cases.Select(c => CaseType(use, c.Name));
        return [type];
    }

    private TypeExpr CaseType(TypeDefUse sum, string name)
    {
        var read = source.ReadType(new Symbol(name), []);
        var type = read?.Declared is { } found && found.CaseName == name && SumTypes.SameDefinition(found.Definition, sum.Definition)
            ? read
            : sum.Definition.Reference(name);
        return SumTypes.Applied(type, sum with { CaseName = name });
    }

    // What is left of a type where a test for another passed. False where that says nothing new.
    private bool Passing(TypeExpr type, Fact fact, out TypeExpr left)
    {
        var asked = fact.Type!;
        return Kept(type, m => Within(m, asked) ? m
            : Relations.Refuses(m, asked) ? null
            // A predicate such as list? names no type that says more than the member does.
            : fact.Value is not null ? m : Keeping(asked, m), out left);
    }

    private bool Kept(TypeExpr type, Func<TypeExpr, bool> passes, out TypeExpr left) =>
        Kept(type, m => passes(m) ? m : null, out left);

    // What is left of a type where each thing that it can be is read as another, or dropped as null. False where that
    // says nothing new: all of it stays as it is, or none does, which is code that does not run.
    private bool Kept(TypeExpr type, Func<TypeExpr, TypeExpr?> read, out TypeExpr left)
    {
        var kept = new System.Collections.Generic.List<TypeExpr>();
        var changed = false;
        foreach (var choice in type is UnionType union ? union.Choices : [type])
        {
            var members = Members(choice).ToList();
            var passed = members.Select(read).OfType<TypeExpr>().ToList();
            var same = passed.Count == members.Count && passed.Zip(members).All(p => ReferenceEquals(p.First, p.Second));
            changed |= !same;
            // A choice that all stays keeps its own name.
            kept.AddRange(same ? [choice] : passed);
        }

        left = !changed || kept.Count == 0 ? type : TypeSubstitution.Union([.. kept]);
        return !ReferenceEquals(left, type);
    }

    // Whether every value of the one type is of the other.
    private static bool Within(TypeExpr member, TypeExpr type)
    {
        if (member.Equals(type)) return true;
        if (type is UnionType union) return union.Choices.Any(c => Within(member, c));
        if (type.Declared is { } asked)
            return member.Declared is { } use && SumTypes.SameDefinition(use.Definition, asked.Definition)
                && (asked.CaseName is null || asked.CaseName == use.CaseName)
                && (asked.Arguments.Count == 0 || asked.Arguments.SequenceEqual(use.Arguments));
        // A constraint that deftype named is a choice of one, which its base type speaks for.
        return member.Declared is null or { Definition.Kind: TypeDefKind.Choice } && Relations.Fits(member, type);
    }

    private static bool CanHold(TypeExpr member, SExprBase value) => member switch
    {
        ValuesType { Open: false } set => set.Values.Any(v => Same(set, v.Value, value)),
        ValuesType => true,
        _ when member.Equals(TypeExpr.Nil) => false,
        // Numbers of different types may be equal.
        NamedType { Arguments.Count: 0, Name: var name } when LiteralName(value) is "Integer" or "Decimal" or "Double" =>
            name is not ("String" or "Keyword" or "Symbol" or "Boolean" or "Char"),
        _ => LiteralName(value) is not { } literal || !Relations.Refuses(new NamedType(literal), member)
    };

    private static TypeExpr OneOf(ValuesType set, Func<SExprBase, bool> keep) =>
        new ValuesType(false, [.. set.Values.Where(v => keep(v.Value))]) { EnumName = set.EnumName };

    // Whether = can give true of two values. A value of an enum is the same however it is spelled.
    private static bool Same(ValuesType set, SExprBase one, SExprBase other) =>
        one.Equals(other) || set.IsEnum && DotNet.SameMember(one, other) || Evaluator.EqualNumbers(one, other);

    // The type without one value, where it lists its values.
    private static TypeExpr Without(TypeExpr type, SExprBase value)
    {
        switch (type)
        {
            case NamedType { Name: "Boolean" } when value is BooleanValue b:
                return new ValuesType(false, new TypeValue(new BooleanValue(!b.Value)));
            case ValuesType { Open: false } set when set.Has(value) && set.Values.Count > 1:
                return OneOf(set, v => !Same(set, v, value));
            case UnionType union:
                var left = union.Choices
                    .Where(c => c is not ValuesType { Open: false, Values: [var only] } || !only.Value.Equals(value))
                    .Select(c => Without(c, value)).ToArray();
                if (left.Length == union.Choices.Count && left.Zip(union.Choices).All(p => ReferenceEquals(p.First, p.Second)))
                    return type;
                return TypeSubstitution.Union(left);
            default:
                return type;
        }
    }

    // What a later clause of a match is given: what no clause before it takes all of.
    public Inferred? LeftFor(Inferred? matched, IEnumerable<MatchClause> earlier) =>
        Given(earlier.SelectMany(Taken), matched);

    // What holds of a value that a clause did not take, as far as its pattern says.
    private IEnumerable<Fact> Taken(MatchClause clause)
    {
        if (clause.Guard is not null) return [];
        if (clause.Pattern is NilValue) return [new(Holds.Some)];
        if (RecordOf(clause.Pattern) is { } record)
            return ((List)clause.Pattern).Rest.All(p => p is Symbol) ? [new(Holds.IsNot, record)] : [];
        if (TypeSyntax.IsLiteral(clause.Pattern)) return [new(Holds.Differ, Value: clause.Pattern)];
        // A type pattern that looks no further, such as (String s), takes every value of its type.
        return Alternatives(clause.Pattern)
            .Where(p => p is List { Count: 2 } typed && typed[1] is Symbol)
            .Select(p => TypeOfPattern(p) is { } type ? new Fact(Holds.IsNot, type) : null)
            .OfType<Fact>();
    }

    // What holds of a value that a clause has taken, as far as its pattern says.
    private Fact? Fitted(SExprBase pattern)
    {
        if (RecordOf(pattern) is { } record) return new(Holds.Is, record);
        var ways = Alternatives(pattern)
            .Select(p => TypeOfPattern(p) is { } type ? new Fact(Holds.Is, type, FoundBy: "the pattern") : null)
            .ToList();
        if (ways.Count == 0 || ways.Contains(null)) return null;
        return ways.Count == 1 ? ways[0] : new(Holds.Either, Ways: [.. ways.Select(way => (IReadOnlyList<Fact>)[way!])]);
    }

    private IEnumerable<SExprBase> Alternatives(SExprBase pattern) =>
        pattern is List { IsEmpty: false, First: Symbol { Name: "or" } } any ? any.Rest.SelectMany(Alternatives) : [pattern];

    // The type that a type pattern names. A class or an interface of the program's is read as Any, which says nothing.
    private TypeExpr? TypeOfPattern(SExprBase pattern)
    {
        if (pattern is not List { Count: >= 2, First: Symbol head } typed || typed.Count % 2 != 0
            || head.Name is "and" or "not" or "?" or "app" or "==" or "quote" or "dict" or "list" or "cons"
            || source.CalleeOf(head) is Callable.Constructor)
            return null;
        var type = PatternType(head) is var (name, _)
            ? new NamedType(name)
            : source.ReadType(head, []);
        return type is null || type.Equals(TypeExpr.Any) ? null : type;
    }
}
