namespace Lispish;

// Whether every value of one type, some of them or none is admitted by another. Admitted is what Admit.Accepts takes,
// with the conversions that it makes; no test that a program wrote is run.
internal static class Relations
{
    public static Verdict Relate(TypeExpr given, TypeExpr wanted)
    {
        if (Same(given, wanted) || AdmitsAll(wanted)) return Verdict.Yes;
        var (have, want) = (Some(given), Some(wanted));
        // No value is of the type given, so there is none to refuse.
        if (have == ValueClasses.None) return Verdict.Yes;
        if ((have & want) == ValueClasses.None) return No(given, wanted);

        switch (given, wanted)
        {
            case (UnionType union, _):
                return OfChoices(union, wanted);
            case (ValuesType { Open: false, IsEnum: false } values, _):
                return OfValues(values, wanted);
            case (_, IntersectionType all):
                return OfAll(all.All.Select(t => Relate(given, t)), given, wanted);
            case (_, UnionType union):
                return IntoChoices(given, union);
            case var _ when ClassConstraints.Relate(given, wanted) is { } answer:
                return ByClass(answer, given, wanted);
            case (IntersectionType all, _):
                var parts = all.All.Select(t => Relate(t, wanted)).ToList();
                return parts.Any(p => p.Answer == Answer.Yes) ? Verdict.Yes
                    : parts.Any(p => p.Answer == Answer.No) ? No(given, wanted)
                    // A refusal is told whichever type of the and gives it.
                    : parts.OrderByDescending(p => p.IsRefusal).First();
            case (BoundedType bounded, _):
                return Relate(bounded.Type, wanted);
            case (WhereType where, _):
                return Relate(where.Type, wanted);
            case (_, BoundedType or WhereType):
                var narrowed = wanted is BoundedType b ? b.Type : ((WhereType)wanted).Type;
                var before = Relate(given, narrowed);
                return before.Answer == Answer.No ? No(given, wanted)
                    : Maybe(before.IsRefusal ? ReasonKind.ItemsNeverFit : ReasonKind.OnlyRunningCanTell, given, wanted, before.Why);
        }

        if ((have & ~Every(wanted)) == ValueClasses.None) return Verdict.Yes;
        if (IsUnknown(given) || given.Equals(TypeExpr.Any)) return Maybe(ReasonKind.Unknown, given, wanted);
        if (RecordIn(given) is { } record && RecordIn(wanted) is { } other) return Records(record, other, given, wanted);
        // What an object satisfies or inherits is not followed, so only a record, which it cannot be, is refused.
        if (given is ReifiedType) return RecordIn(wanted) is { Unsure: false } ? No(given, wanted) : Verdict.Yes;

        return (given, wanted) switch
        {
            (TupleType held, TupleType asked) => Tuples(held, asked),
            (TupleType held, NamedType { Name: "Seq", Arguments: [var item] }) => TupleIntoSeq(held, item, wanted),
            (NamedType { Name: DictionaryTypes.Name }, NamedType asked) when DictionaryTypes.Is(asked) => Verdict.Yes,
            (NamedType { Name: DictionaryTypes.Name } held, NamedType asked) when asked.Name != held.Name
                && DictionaryTypes.Of(asked) is { } said => held.Arguments is [var key, var value]
                ? OfDictionary((key, value), said)
                : Maybe(ReasonKind.OnlyRunningCanTell, given, wanted),
            (NamedType held, NamedType { Name: DictionaryTypes.Name, Arguments.Count: 2 } asked) when held.Name != asked.Name
                // The nil that .NET permits as a value is not one that the dictionary need hold.
                && DictionaryTypes.Of(held) is { } said => OfDictionary(
                    (said.Key, TypeSubstitution.WithoutNil(said.Value)), (asked.Arguments[0], asked.Arguments[1])),
            (_, ShapeType shape) => IntoShape(given, shape),
            (ShapeType shape, NamedType { Name: "Map", Arguments: [var key, var value] }) => ShapeIntoMap(shape, key, value, wanted),
            (FunctionType held, FunctionType asked) => Functions(held, asked),
            (NamedType held, NamedType asked) => Named(held, asked, have),
            _ => Maybe(Partly(given, have, want), given, wanted)
        };
    }

    private static Verdict ByClass(Answer answer, TypeExpr given, TypeExpr wanted) => answer switch
    {
        Answer.Yes => Verdict.Yes,
        Answer.No => No(given, wanted),
        _ => Maybe(ReasonKind.NotAll, given, wanted)
    };

    public static bool Fits(TypeExpr given, TypeExpr wanted) => Relate(given, wanted).Answer == Answer.Yes;

    public static bool Never(TypeExpr given, TypeExpr wanted) => Relate(given, wanted).Answer == Answer.No;

    // Nothing is said of a type that is not known.
    public static bool Judges(TypeExpr given) => !(given.Equals(TypeExpr.Any) || given is TypeVariable or GenericType);

    public static bool Refuses(TypeExpr given, TypeExpr wanted) => Judges(given) && Relate(given, wanted).IsRefusal;

    // Whether no value is of both, as far as either type can tell.
    public static bool Disjoint(TypeExpr a, TypeExpr b) =>
        Relate(a, b).Answer == Answer.No && Relate(b, a).Answer == Answer.No;

    private static Verdict No(TypeExpr given, TypeExpr wanted, Reason? because = null) =>
        new(Answer.No, new(ReasonKind.Mismatch, given, wanted, because));

    private static Verdict Maybe(ReasonKind kind, TypeExpr given, TypeExpr wanted, Reason? because = null) =>
        new(Answer.Maybe, new(kind, given, wanted, because));

    private static Reason? At(Reason? why, PathStep step) => why is null ? null : why with { Path = [step, .. why.Path] };

    private static ReasonKind Partly(TypeExpr given, ValueClasses have, ValueClasses want) =>
        have.HasFlag(ValueClasses.Nil) && !want.HasFlag(ValueClasses.Nil) ? ReasonKind.MayBeNil
        : given is NamedType named && Unify.IsNumber(named.Name) ? ReasonKind.NarrowerNumber
        : ReasonKind.NotAll;

    private static bool Same(TypeExpr a, TypeExpr b) =>
        ReferenceEquals(a, b) || a.GetType() == b.GetType() && a.Equals(b) && a.WorkedOut == b.WorkedOut && (a, b) switch
        {
            // Two declarations can be written alike, as two modules' Shape are.
            (NamedType x, NamedType y) => Equals(x.Declared?.Definition, y.Declared?.Definition)
                && x.Arguments.Zip(y.Arguments).All(p => Same(p.First, p.Second)),
            (DeclaredType x, DeclaredType y) => x.IsRecord == y.IsRecord && !(Written(x) && Written(y) && x.Module != y.Module) && ReferenceEquals((x as RunRecord)?.Record, (y as RunRecord)?.Record),
            _ => true
        };

    // A record that the text declares says which module it is of, even where that is none.
    private static bool Written(DeclaredType type) =>
        type is WrittenRecord { Declared.Definition.Kind: TypeDefKind.Record };

    // The types of which the run asks nothing.
    private static bool IsUnknown(TypeExpr type) =>
        TypeArguments.SumOf(type) is null && type switch
        {
            NamedType or DeclaredType or TypeVariable or TupleType or ShapeType or UnionType
                or IntersectionType or ValuesType or BoundedType or WhereType or FunctionType => false,
            _ => true
        };

    private static bool AdmitsAll(TypeExpr type) => type switch
    {
        _ when IsUnknown(type) => true,
        NamedType named => named.Name == "Any",
        ValuesType values => values.Open,
        TypeVariable variable => variable.Constraints.Count == 0,
        UnionType union => union.Choices.Any(AdmitsAll),
        IntersectionType all => all.All.All(AdmitsAll),
        _ => false
    };

    // The classes of which a value may be of the type; more than there are is safe, and fewer is not.
    private static ValueClasses Some(TypeExpr type)
    {
        if (IsUnknown(type)) return ValueClasses.Everything;
        if (TypeArguments.SumOf(type) is not null) return ValueClasses.Record;
        return type switch
        {
            NamedType named => SomeNamed(named),
            ReifiedType => ValueClasses.Held,
            DeclaredType declared => declared.IsRecord || declared.Declared?.Definition.Kind == TypeDefKind.Sum
                && declared is not DeclaredProtocol ? ValueClasses.Record : ValueClasses.Everything,
            UnionType union => union.Choices.Aggregate(ValueClasses.None, (all, c) => all | Some(c)),
            IntersectionType all => all.All.Aggregate(ValueClasses.Everything, (both, c) => both & Some(c)),
            ValuesType { Open: false } values => values.Values.Aggregate(
                // A value of an enum may be spelled otherwise than it is listed.
                values.IsEnum ? ValueClasses.Keyword | ValueClasses.String | ValueClasses.NetObject : ValueClasses.None,
                (all, v) => all | Probes.ClassOf(v.Value)),
            ValuesType => ValueClasses.Everything,
            BoundedType bounded => Some(bounded.Type),
            WhereType where => Some(where.Type),
            ShapeType => ValueClasses.Map,
            TupleType => ValueClasses.List | ValueClasses.Vector | ValueClasses.Set | ValueClasses.Array
                | ValueClasses.Collection | ValueClasses.Sequence,
            FunctionType => ValueClasses.Callable,
            TypeVariable variable => variable.Constraints.Count == 0
                ? ValueClasses.Everything
                : Probes.Of(type).Some | ValueClasses.Composite,
            _ => ValueClasses.Everything
        };
    }

    private static ValueClasses SomeNamed(NamedType type) => type.Name switch
    {
        "Any" => ValueClasses.Everything,
        "nil" => ValueClasses.Nil,
        "Nothing" => ValueClasses.None,
        "Object" => ValueClasses.Everything & ~ValueClasses.Nil,
        "Keyword" => ValueClasses.Keyword,
        "Symbol" => ValueClasses.Symbol,
        "List" => ValueClasses.List,
        "Vector" => ValueClasses.Vector,
        "Set" => ValueClasses.Set,
        "Map" => ValueClasses.Map,
        "LazySeq" => ValueClasses.LazySeq,
        "Seq" => type.Arguments.Count == 0 ? ValueClasses.Seqable : ValueClasses.Seqable & ~ValueClasses.Map,
        "Array" when type.Arguments.Count > 0 => ValueClasses.Array,
        "Function" => ValueClasses.Callable,
        "Atom" => ValueClasses.Atom,
        "TRef" => ValueClasses.TRef,
        QueueValue.TypeName => ValueClasses.Queue,
        "Pid" => ValueClasses.Pid,
        "Ref" => ValueClasses.Ref,
        "Chan" => ValueClasses.Chan,
        "Agent" => ValueClasses.Agent,
        DictionaryTypes.Name => ValueClasses.Held,
        "Frame" => ValueClasses.Frame,
        "GroupedFrame" => ValueClasses.GroupedFrame,
        "Plan" => ValueClasses.Plan,
        "Integer" or "BigInteger" or "Ratio" or "Number" or "Boolean" or "String" or "Char" => Probes.Of(type).Some,
        _ => SomeDotNet(type)
    };

    private static ValueClasses SomeDotNet(NamedType type)
    {
        // A name that nothing here has may be a record, or an interface or protocol that a program declares.
        if (DotNetNamed(type.Name) is not { } found)
            return type.Declared is { Definition.Kind: TypeDefKind.Record } ? ValueClasses.Record : ValueClasses.Everything;
        var some = Probes.Of(type).Some;
        // A number or text converts to no object of another type than these.
        if (found.IsPrimitive || found == typeof(decimal) || found == typeof(string)) return some;
        if (found == typeof(Guid) || found == typeof(DateTime)) return some;
        some |= ValueClasses.Held;
        if (found.IsEnum) some |= ValueClasses.Keyword | ValueClasses.Set;
        if (typeof(Delegate).IsAssignableFrom(found)) some |= ValueClasses.Callable;
        if (found.IsInterface) some |= ValueClasses.Composite;
        return some;
    }

    private static Type? DotNetNamed(string name) =>
        TypeRules.Find(name) ?? (TypeRules.TryFindConstraint(name, out var open) ? open : null);

    // The classes of which every value is of the type; fewer than there are is safe, and more is not.
    private static ValueClasses Every(TypeExpr type) => type switch
    {
        NamedType { Name: "nil" } => ValueClasses.Nil,
        NamedType { Name: "Object" } => ValueClasses.Everything & ~ValueClasses.Nil,
        NamedType named when TypeRules.Sequences.Contains(named.Name) && named.Name != "Array" =>
            named.Arguments.All(AdmitsAll) ? SomeNamed(named) & ~(named.Name == "Seq" ? ValueClasses.Record | ValueClasses.Frame : 0)
            : ValueClasses.None,
        NamedType { Arguments.Count: > 0 } => ValueClasses.None,
        NamedType { Name: "Keyword" or "Symbol" or "Function" or "Atom" or "TRef" or QueueValue.TypeName or "Pid" or "Ref" or "Chan" or "Agent"
            or "Frame" or "GroupedFrame" or "Plan" } named => SomeNamed(named),
        // The probes of a collection or a keyword hold nothing, so they say nothing of the others of its class.
        NamedType named when DotNetNamed(named.Name) is not null => Probes.Of(named).Every & ValueClasses.Scalars,
        TypeVariable => Probes.Of(type).Every & ValueClasses.Scalars,
        _ => ValueClasses.None
    };

    private static Verdict OfChoices(UnionType union, TypeExpr wanted)
    {
        var each = union.Choices.Where(c => Some(c) != ValueClasses.None)
            .Select(c => (Choice: c, Verdict: Relate(c, wanted))).ToList();
        if (each.All(c => c.Verdict.Answer == Answer.Yes)) return Verdict.Yes;
        var refused = each.First(c => c.Verdict.Answer != Answer.Yes);
        if (each.All(c => c.Verdict.Answer == Answer.No)) return No(union, wanted, refused.Verdict.Why);
        if (each.All(c => c.Verdict.IsRefusal))
            return Maybe(ReasonKind.ItemsNeverFit, union, wanted, refused.Verdict.Why);
        // A number that may not be whole is not reported by itself, so a nil that is refused is all there is to report.
        var nil = each.Any(c => c.Choice.Equals(TypeExpr.Nil) && c.Verdict.Answer != Answer.Yes)
            && each.All(c => c.Verdict.Answer == Answer.Yes || c.Choice.Equals(TypeExpr.Nil)
                || c.Verdict is { IsRefusal: false, Why.Kind: ReasonKind.NarrowerNumber });
        return Maybe(nil ? ReasonKind.MayBeNil : ReasonKind.SomeChoicesDoNot, union, wanted, refused.Verdict.Why);
    }

    private static Verdict IntoChoices(TypeExpr given, UnionType union)
    {
        var each = union.Choices.Select(c => Relate(given, c)).ToList();
        if (each.Any(v => v.Answer == Answer.Yes)) return Verdict.Yes;
        if (each.All(v => v.Answer == Answer.No)) return No(given, union, each[0].Why);
        // A choice that is merely unsure leaves the whole unsure, whatever another is refused for.
        var why = each.Where(v => v.Answer == Answer.Maybe).OrderBy(v => v.IsRefusal).First().Why!;
        return Maybe(why.Kind, given, union, why);
    }

    private static Verdict OfAll(IEnumerable<Verdict> parts, TypeExpr given, TypeExpr wanted)
    {
        var each = parts.ToList();
        if (each.All(v => v.Answer == Answer.Yes)) return Verdict.Yes;
        var worst = each.MinBy(v => (v.Answer, !v.IsRefusal));
        return worst.Answer == Answer.No
            ? No(given, wanted, worst.Why)
            : Maybe(worst.Why!.Kind, given, wanted, worst.Why);
    }

    private static Verdict OfValues(ValuesType values, TypeExpr wanted)
    {
        var each = values.Values.Select(v => Admits(v.Value, wanted)).Distinct().ToList();
        return each is [Answer.Yes] ? Verdict.Yes
            : each is [Answer.No] ? No(values, wanted)
            : Maybe(each.Contains(Answer.No) ? ReasonKind.SomeChoicesDoNot : ReasonKind.OnlyRunningCanTell, values, wanted);
    }

    // Whether one value, as a type lists it, is admitted without running anything that the program wrote.
    private static Answer Admits(SExprBase value, TypeExpr type)
    {
        switch (type)
        {
            case UnionType union:
                return union.Choices.Max(c => Admits(value, c));
            case IntersectionType all:
                return all.All.Min(c => Admits(value, c));
            case WhereType where:
                return Least(Admits(value, where.Type), Answer.Maybe);
            case BoundedType bounded:
                // A bound can only be asked of a value of what it is put on.
                var of = Admits(value, bounded.Type);
                return of == Answer.No ? of : bounded.Bounds.Aggregate(of, (so, b) => Least(so, Holds(value, b)));
        }

        // A union that the run reads asks a test which values are its own.
        if (Admit.Accepts(value, type, static (_, _) => false)) return Answer.Yes;
        return Admit.Accepts(value, type, static (_, _) => true) ? Answer.Maybe : Answer.No;

        static Answer Least(Answer a, Answer b) => a < b ? a : b;

        static Answer Holds(SExprBase value, Bound bound)
        {
            if (bound.Constraint?.Native is not { } holds) return Answer.Maybe;
            try
            {
                return holds(value, bound.Values) ? Answer.Yes : Answer.No;
            }
            catch (Exception e) when (e is EvalException or InvalidCastException or ArgumentException
                or System.Text.RegularExpressions.RegexMatchTimeoutException)
            {
                return Answer.Maybe;
            }
        }
    }

    // Of two places that are not sure, the one that is reported says more of the whole.
    private static Verdict Telling(Verdict? first, Verdict next) =>
        first is { } kept && (kept.IsRefusal || !next.IsRefusal) ? kept : next;

    // Each place, with what is held there and what is wanted of it. An empty collection holds nothing that differs.
    private static Verdict Items(IEnumerable<(PathStep Step, TypeExpr Held, TypeExpr Asked)> places, TypeExpr given,
        TypeExpr wanted)
    {
        Verdict? unsure = null;
        foreach (var (step, held, asked) in places)
        {
            var item = Relate(held, asked);
            if (item.Answer == Answer.No) return Maybe(ReasonKind.ItemsNeverFit, given, wanted, At(item.Why, step));
            if (item.Answer == Answer.Maybe)
                unsure = Telling(unsure, Maybe(item.Why!.Kind, given, wanted, At(item.Why, step)));
        }

        return unsure ?? Verdict.Yes;
    }

    // A tuple with places is never empty, so one that never fits leaves no value in common.
    private static Verdict TupleIntoSeq(TupleType given, TypeExpr item, TypeExpr wanted)
    {
        var verdict = Items(given.Items.Select((t, i) => (new PathStep(i), t, item)), given, wanted);
        return verdict.Why?.Kind == ReasonKind.ItemsNeverFit ? No(given, wanted, verdict.Why.Because) : verdict;
    }

    private static Verdict Named(NamedType given, NamedType wanted, ValueClasses have)
    {
        // A process of one server is no process of another.
        if (given is { Name: "Pid", Arguments: [ServerType one] } && wanted is { Name: "Pid", Arguments: [ServerType other] })
            return one.Definition.IsSame(other.Definition) ? Verdict.Yes : No(given, wanted);
        var sameHead = given.Name == wanted.Name || wanted.Name == "Seq" && TypeRules.Sequences.Contains(given.Name);
        // A lazy sequence arrives whatever it holds, but each item is checked as it is used, so its items are compared too.
        if (sameHead && wanted.Arguments.Count > 0)
        {
            // The columns of a frame are all there are, which is not how one shape takes another.
            if (FrameSchema.Of(given) is { } held && FrameSchema.Of(wanted) is { } asked)
                return Maybe(FrameSchema.Never(held, asked) ? ReasonKind.ItemsNeverFit : ReasonKind.NotAll, given, wanted);
            // A queue keeps its type from when it is made, so one of another type is another queue.
            if (wanted is { Name: QueueValue.TypeName, Arguments: [var kept] } && given.Arguments is [var stored]
                && !Unify.HasVariables(stored))
                return QueueValue.Holds(stored, kept) ? Verdict.Yes : No(given, wanted);
            // An atom or a tref that has a type keeps it, so one of another type does not fit either (ADR 0013).
            if (wanted is { Name: "Atom" or "TRef", Arguments: [var asked1] } && given.Arguments is [var said]
                && KeptType.Asks(asked1) && KeptType.Asks(said))
                return QueueValue.Holds(said, asked1) ? Verdict.Yes : No(given, wanted);
            if (given.Arguments.Count == wanted.Arguments.Count && (have & ~SomeNamed(wanted)) == ValueClasses.None)
                return Items(given.Arguments.Zip(wanted.Arguments).Select((p, i) => (new PathStep(i), p.First, p.Second)),
                    given, wanted);
        }

        if (wanted.Arguments.Count == 0 && given.Name == wanted.Name) return Verdict.Yes;

        var kind = Partly(given, have, Some(wanted));
        if (DotNetNamed(given.Name) is not { } from || DotNetNamed(wanted.Name) is not { } to)
            return Maybe(kind, given, wanted);
        // Being assignable in .NET is not enough, where values of other kinds fit the one and not the other.
        if (to.IsAssignableFrom(from) && (have & ~ValueClasses.Held & ~Every(wanted)) == ValueClasses.None)
            return Verdict.Yes;
        var shared = have & Some(wanted);
        return (shared & ~ValueClasses.Held) == ValueClasses.None && from.IsSealed && to.IsSealed
            && !from.IsAssignableFrom(to) && !to.IsAssignableFrom(from)
            ? No(given, wanted)
            : Maybe(kind, given, wanted);
    }

    // What is known of a type that only records are of: the name of one, the union it belongs to, or both.
    private sealed record RecordFacts(string? Name, TypeDef? Sum, IReadOnlyList<TypeExpr> Arguments, RecordType? Record = null)
    {        // A name that nothing here has, which may not be a record's at all.
        public bool Unsure { get; init; }

        public string? Module { get; init; }

        // A record that the text declares, whose module is then known, even where it is in none.
        public bool Written { get; init; }
    }

    private static RecordFacts? RecordIn(TypeExpr type)
    {
        if (TypeArguments.SumOf(type) is { } use) return new(use.CaseName, use.Definition, use.Arguments);
        return type switch
        {
            RunRecord { Record: var record } declared => new(record.Name, record.Sum, declared.Arguments, record),
            WrittenRecord known => new(known.Name,
                known.Declared?.Definition is { Kind: TypeDefKind.Sum } of ? of : null, known.Arguments)
                { Module = known.Module, Written = Written(known) },
            DeclaredUnion { Declared.Definition: { Kind: TypeDefKind.Sum } sum } declared =>
                new(null, sum, declared.Arguments),
            DeclaredUnion { Declared: null } union => new(union.Name, null, []) { Unsure = true },
            NamedType named when !BuiltInType.All.ContainsKey(named.Name) && named.Name != QueueValue.TypeName
                && DotNetNamed(named.Name) is null =>
                new(named.Name, null, []) { Unsure = named.Declared is not { Definition.Kind: TypeDefKind.Record } },
            _ => null
        };
    }

    private static Verdict Records(RecordFacts given, RecordFacts wanted, TypeExpr held, TypeExpr asked)
    {
        // A union that is given only by its name has the cases that are said to be of it.
        if (wanted is { Unsure: true, Sum: null } && given.Sum?.Name == wanted.Name) return Verdict.Yes;
        if (given.Unsure || wanted.Unsure)
            return given.Name == wanted.Name && wanted.Sum is null
                ? Verdict.Yes
                : Maybe(ReasonKind.Unknown, held, asked);

        if (given.Name is { } name && wanted.Name is { } other && name != other
            || TypeExpr.OfTwoModules(given.Module, wanted.Module)
            || given.Written && wanted.Written && given.Module != wanted.Module
            || given.Record is not null && wanted.Record is not null && given.Record != wanted.Record
            || given.Sum is { } sum && wanted.Sum is { } of && !SumTypes.SameDefinition(sum, of)
            || wanted.Sum is not null && given.Sum is null && given.Record is not null
            || given is { Name: null, Sum: { } whole } && wanted.Name is { } one && whole.Case(one) is null)
            return No(held, asked);

        if (wanted.Name is not null && given.Name is null || wanted.Sum is not null && given.Sum is null)
            return Maybe(ReasonKind.NotAll, held, asked);

        if (TypeArguments.AllowAnything(wanted.Arguments)) return Verdict.Yes;
        var definition = wanted.Sum ?? given.Sum;
        if (definition is null || given.Arguments.Count != wanted.Arguments.Count
            || wanted.Arguments.Count != definition.Parameters.Count)
            return Maybe(ReasonKind.NotAll, held, asked);

        return Items(given.Arguments.Zip(wanted.Arguments).SelectMany((p, i) =>
        {
            var variance = definition.VarianceOf(i);
            var places = new System.Collections.Generic.List<(PathStep, TypeExpr, TypeExpr)>();
            if (variance is Variance.Covariant or Variance.Invariant) places.Add((new(i), p.First, p.Second));
            if (variance is Variance.Contravariant or Variance.Invariant) places.Add((new(i), p.Second, p.First));
            return places;
        }), held, asked);
    }

    private static Verdict Tuples(TupleType given, TupleType wanted)
    {
        if (given.Items.Count != wanted.Items.Count) return No(given, wanted);
        var each = given.Items.Zip(wanted.Items).Select((p, i) => (Step: new PathStep(i), Verdict: Relate(p.First, p.Second)))
            .ToList();
        foreach (var (step, verdict) in each)
            if (verdict.Answer == Answer.No) return No(given, wanted, At(verdict.Why, step));
        Verdict? unsure = null;
        foreach (var (step, verdict) in each)
            if (verdict.Answer == Answer.Maybe)
                unsure = Telling(unsure, Maybe(verdict.Why!.Kind, given, wanted, At(verdict.Why, step)));
        return unsure ?? Verdict.Yes;
    }

    // The keys and values of two dictionaries, where one of the two is named as .NET names it.
    private static Verdict OfDictionary((TypeExpr Key, TypeExpr Value) given, (TypeExpr Key, TypeExpr Value) wanted) => Items(
        [(new PathStep(0), given.Key, wanted.Key), (new PathStep(1), given.Value, wanted.Value)],
        new NamedType(DictionaryTypes.Name, given.Key, given.Value),
        new NamedType(DictionaryTypes.Name, wanted.Key, wanted.Value));

    // A dictionary may hold more than its type says, so a key that is not said may be there with any value.
    private static Verdict IntoShape(TypeExpr given, ShapeType wanted)
    {
        var held = given as ShapeType;
        var (key, value) = given is NamedType { Name: "Map", Arguments: [var k, var v] } ? (k, v) : (null, null);
        Verdict? unsure = null;
        if ((Some(given) & ~ValueClasses.Map) != ValueClasses.None)
            unsure = Maybe(Partly(given, Some(given), ValueClasses.Map), given, wanted);

        foreach (var entry in wanted.Entries)
        {
            var at = new PathStep(0, new KeywordValue(entry.Key));
            if (held?.Entries.FirstOrDefault(e => e.Key == entry.Key) is { } has)
            {
                var verdict = Relate(has.Type, entry.Type);
                if (verdict.Answer == Answer.No && !(has.Optional && entry.Optional))
                    return No(given, wanted, At(verdict.Why, at));
                if (verdict.Answer != Answer.Yes)
                    unsure = Telling(unsure, Maybe(verdict.Why!.Kind, given, wanted, At(verdict.Why, at)));
                if (has.Optional && !entry.Optional) unsure ??= Missing(at);
                continue;
            }

            if (!entry.Optional && key is not null)
            {
                if (Relate(new NamedType("Keyword"), key).Answer == Answer.No) return No(given, wanted);
                var under = Relate(value!, entry.Type);
                if (under.Answer == Answer.No) return No(given, wanted, At(under.Why, at));
                if (under.IsRefusal)
                    unsure = Telling(unsure, Maybe(ReasonKind.ItemsNeverFit, given, wanted, At(under.Why, at)));
            }

            if (!entry.Optional || !AdmitsAll(entry.Type)) unsure ??= Missing(at);
        }

        return unsure ?? Verdict.Yes;

        Verdict Missing(PathStep at) =>
            new(Answer.Maybe, new Reason(ReasonKind.MissingKey, given, wanted) { Path = [at] });
    }

    private static Verdict ShapeIntoMap(ShapeType given, TypeExpr key, TypeExpr value, TypeExpr wanted)
    {
        Verdict? unfit = null;
        foreach (var entry in given.Entries.Where(e => !e.Optional))
        {
            var at = new PathStep(0, new KeywordValue(entry.Key));
            if (Relate(new NamedType("Keyword"), key).Answer == Answer.No) return No(given, wanted);
            var held = Relate(entry.Type, value);
            if (held.Answer == Answer.No) return No(given, wanted, At(held.Why, at));
            if (held.IsRefusal) unfit ??= Maybe(ReasonKind.ItemsNeverFit, given, wanted, At(held.Why, at));
        }

        return unfit ?? Maybe(ReasonKind.NotAll, given, wanted);
    }

    // Any function is admitted where one is wanted, so only the types that cannot go wrong in a call are a yes.
    private static Verdict Functions(FunctionType given, FunctionType wanted) =>
        given.Parameters.Count == wanted.Parameters.Count && given.Rest is null && wanted.Rest is null
        && given.Keys is null && wanted.Keys is null
        && wanted.Parameters.Zip(given.Parameters).All(p => Relate(p.First, p.Second).Answer == Answer.Yes)
        && Relate(given.Result, wanted.Result).Answer == Answer.Yes
            ? Verdict.Yes
            : Maybe(ReasonKind.OnlyRunningCanTell, given, wanted);
}
