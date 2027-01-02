namespace Lispish;

// Whether a value is of a type, asked at run time, by expect and matches?, and of what is written. This file decides by
// recursion; Admit.Deep.cs decides what a generic union holds without the thread's stack, and
// Admit.Explain.cs says what does not fit, and where.
internal static partial class Admit
{
    /// <summary>
    /// Whether the value is of the type. <paramref name="passes"/> runs a test that was written, as of where; without it,
    /// such a test is taken to pass.
    /// </summary>
    public static bool Accepts(SExprBase value, TypeExpr type, Func<SExprBase, SExprBase, bool>? passes = null) => type switch
    {
        _ when TypeArguments.SumOf(type) is { } use => TypeArguments.IsOf(value, use)
            && (use.Arguments.Count == 0 || AcceptsArguments((RecordValue)value, use.Arguments, passes)),
        NamedType named => AcceptsNamed(value, named, passes),
        WrittenRecord known => value is RecordValue made && made.Type.Name == known.Name,
        RunType declared => IsOfDeclared(value, declared, passes)
            && (declared.Arguments.Count == 0 || value is not RecordValue { Type.Sum: not null } applied
                || AcceptsArguments(applied, declared.Arguments, passes)),
        UnionType union => AnyAccepts(value, union.Choices, passes),
        IntersectionType all => AllAccept(value, all.All, passes),
        ValuesType values => values.Open || values.Has(value),
        BoundedType bounded => Accepts(value, bounded.Type, passes) && AcceptsOwn(value, bounded, passes),
        WhereType where => Accepts(value, where.Type, passes) && AcceptsOwn(value, where, passes),
        ShapeType shape => value is MapValue map && AcceptsShape(map, shape, passes),
        TupleType tuple => AcceptsTuple(value, tuple, passes),
        FunctionType => Evaluator.IsCallable(value),
        TypeVariable variable => variable.Constraints.Count == 0 || MeetsAll(value, variable),
        _ => true
    };

    // Without what runs a union's test, it is taken to pass.
    internal static bool IsOfDeclared(SExprBase value, RunType type, Func<SExprBase, SExprBase, bool>? passes) => type switch
    {
        RunRecord record => value is RecordValue made && made.Type == record.Record,
        TestedType tested => IsOfOwnUnion(value, tested) || (passes?.Invoke(tested.Test, value) ?? true),
        _ => false
    };

    // Whether the value is a case of the union, where that can be told without running the union's test: one that this very
    // declaration made, or, for a test that require made, one of a union of that name. A declaration's test looks up each case's name?, which therefore has to be the one that defrecord made.
    internal static bool IsOfOwnUnion(SExprBase value, TestedType type) =>
        type.Test is BuiltinFunction { TestsUnion: var (space, union) } && IsCaseOf(value, space, union)
        || type.Declared is { } use && value is RecordValue { Type: { Sum: { } sum, Scope: { } scope } made }
        && ReferenceEquals(sum, use.Definition) && ReferenceEquals(type.Test, sum.OwnTest)
        && scope.TryLookup(made.Predicate, out var test) && test is BuiltinFunction builtin && builtin.Tests == made;

    internal static bool IsCaseOf(SExprBase value, string space, string union) =>
        value is RecordValue { Type.Union: { } of } && of.Name == union && (of.Space ?? "") == space;

    // Lambdas are kept in methods of their own: what one reads is allocated on entry to the method that declares it,
    // whether or not it is reached.
    private static bool AnyAccepts(SExprBase value, IReadOnlyList<TypeExpr> choices, Func<SExprBase, SExprBase, bool>? passes)
    {
        for (var i = 0; i < choices.Count; i++)
            if (Accepts(value, choices[i], passes))
                return true;
        return false;
    }

    private static bool AllAccept(SExprBase value, IReadOnlyList<TypeExpr> types, Func<SExprBase, SExprBase, bool>? passes)
    {
        for (var i = 0; i < types.Count; i++)
            if (!Accepts(value, types[i], passes))
                return false;
        return true;
    }

    private static bool AcceptsShape(MapValue map, ShapeType shape, Func<SExprBase, SExprBase, bool>? passes)
    {
        var keys = shape.Keys;
        for (var i = 0; i < keys.Length; i++)
        {
            var entry = shape.Entries[i];
            if (map.Items.TryGetValue(keys[i], out var held) ? !Accepts(held, entry.Type, passes) : !entry.Optional)
                return false;
        }

        return true;
    }

    private static bool AcceptsTuple(SExprBase value, TupleType tuple, Func<SExprBase, SExprBase, bool>? passes) => value switch
    {
        VectorValue vector => vector.Items.Length == tuple.Items.Count && AcceptsPlaces(vector.Items, tuple, passes),
        _ => TypeRules.Items(value)?.ToArray() is { } items && items.Length == tuple.Items.Count
             && AcceptsPlaces(items, tuple, passes)
    };

    private static bool AcceptsPlaces<T>(T items, TupleType tuple, Func<SExprBase, SExprBase, bool>? passes)
        where T : IReadOnlyList<SExprBase>
    {
        for (var i = 0; i < tuple.Items.Count; i++)
            if (!Accepts(items[i], tuple.Items[i], passes))
                return false;
        return true;
    }

    private static bool MeetsAll(SExprBase value, TypeVariable variable) =>
        value is not NilValue && variable.Constraints.All(c => TypeRules.Meets(TypeRules.CarrierOf(value), c));

    // The bounds or the test of a type, for a value already found to be of what they are put on.
    internal static bool AcceptsOwn(SExprBase value, TypeExpr type, Func<SExprBase, SExprBase, bool>? passes) => type switch
    {
        BoundedType bounded => AllWithin(value, bounded.Bounds, passes),
        WhereType where => passes?.Invoke(where.Test, value) ?? true,
        _ => true
    };

    private static bool AllWithin(SExprBase value, IReadOnlyList<Bound> bounds, Func<SExprBase, SExprBase, bool>? passes)
    {
        for (var i = 0; i < bounds.Count; i++)
            if (!Within(value, bounds[i], passes))
                return false;
        return true;
    }

    private static bool AcceptsNamed(SExprBase value, NamedType type, Func<SExprBase, SExprBase, bool>? passes) => type.Name switch
    {
        "Any" => true,
        "nil" => value is NilValue,
        "Nothing" => false,
        _ when value is NilValue => false,
        "Object" => true,
        "Integer" or "BigInteger" => value is IntValue or BigIntValue or ByteValue,
        "Ratio" => value is RatioValue or IntValue or BigIntValue or ByteValue,
        "Number" => value is IntValue or BigIntValue or ByteValue or RatioValue or FloatValue or DoubleValue or DecimalValue,
        "Keyword" => value is KeywordValue,
        "Symbol" => value is Symbol,
        "List" => value is List list && (type.Arguments is not [var item] || Remembered.Cells(list, item, passes)),
        "Vector" => value is VectorValue vector && (type.Arguments is not [var item] || Remembered.Array(vector.Items, 0, item, passes)),
        "Array" when type.Arguments.Count > 0 => value is DotNetObject { Value: System.Array } && AllOf(TypeRules.Items(value)!, type, passes),
        "Set" => value is SetValue set && (type.Arguments is not [_] || AcceptsSet(set, type, passes)),
        // A lazy sequence is not run to see what is in it.
        "LazySeq" => value is LazySeq,
        // What is walked without a list of its items is not run to see what is in it.
        "Seq" => type.Arguments is [var item] && value is ISequence sequence && Lispish.Sequences.IsSequence(value)
            ? Remembered.Sequence(sequence, item, passes)
            : TypeRules.Items(value) is { } items ? AllOf(items, type, passes)
            : TypeRules.IsWalkedOnce(value) || type.Arguments.Count == 0 && Evaluator.IsSeqable(value),
        "Map" => value is MapValue map && (type.Arguments is not [var key, var held]
            || AcceptsMap(map, type, key, held, passes)),
        "Function" => Evaluator.IsCallable(value),
        "Atom" => value is AtomCell atom && (type.Arguments is not [var item] || AcceptsCell(atom, item, passes)),
        "TRef" => value is TRefCell tref && (type.Arguments is not [var item] || AcceptsCell(tref, item, passes)),
        "Pid" => value is PidValue pid && (type.Arguments is not [ServerType server]
            || pid.Server is { } runs && server.Definition.IsSame(runs)),
        QueueValue.TypeName => value is QueueValue queue
            && (type.Arguments is not [var item] || QueueValue.Holds(queue.Item, item)),
        "Ref" => value is RefValue,
        "Chan" => value is ChanValue,
        "Agent" => value is AgentCell,
        DictionaryTypes.Name => DictionaryTypes.IsHeld(value, out var dictionary) && AcceptsDictionary(dictionary, type, passes),
        "Frame" => value is FrameValue frame && (type.Arguments is not [var columns] || FrameSchema.Columns(columns) is not { } wanted
            || FrameSchema.Find(frame, wanted, type, passes) is null),
        "GroupedFrame" => value is GroupedFrameValue,
        // A plan has not run, so its columns are not yet there to look at.
        "Plan" => value is LazyFrameValue,
        "Boolean" => value is BooleanValue,
        "String" => value is StringValue,
        "Char" => value is CharacterValue,
        _ => AcceptsFound(value, type.Name)
    };

    // An atom that keeps a type is judged by that type, and one that keeps none by what it holds now.
    private static bool AcceptsCell(AtomCell atom, TypeExpr item, Func<SExprBase, SExprBase, bool>? passes) =>
        atom.Kept is { } kept && KeptType.Asks(item) ? kept.Is(item) : Accepts(atom.Value, item, passes);

    private static bool AcceptsCell(TRefCell tref, TypeExpr item, Func<SExprBase, SExprBase, bool>? passes) =>
        Evaluator.KeptOf(tref) is { } kept && KeptType.Asks(item)
            ? kept.Is(item)
            : Accepts(Transaction.Current?.Read(tref) ?? tref.Value, item, passes);

    private static bool AcceptsSet(SetValue set, NamedType type, Func<SExprBase, SExprBase, bool>? passes)
    {
        if (Remembered.IsMarked(set.Items, type)) return true;
        foreach (var item in set.Items)
            if (!Accepts(item, type.Arguments[0], passes))
                return false;
        Remembered.Mark(set.Items, set.Count, type, passes);
        return true;
    }

    // The entries change, so what was found of them is not kept.
    private static bool AcceptsDictionary(System.Collections.IDictionary held, NamedType type,
        Func<SExprBase, SExprBase, bool>? passes)
    {
        if (type.Arguments is not [var key, var value]) return true;
        var (keys, values) = DictionaryTypes.Guaranteed(held, key, value);
        var kept = (held as IKeptDictionary)?.Keeps;
        if (kept?.Key is { } keptKey && KeptType.Asks(key))
        {
            if (!keptKey.Is(key)) return false;
            keys = true;
        }

        if (kept?.Value is { } keptValue && KeptType.Asks(value))
        {
            if (!keptValue.Is(value)) return false;
            values = true;
        }

        // One that new or .NET made has the type that .NET gave it, which a declaration has to match.
        if (held is not IKeptDictionary && !DictionaryTypes.Matches(held, key, value)) return false;
        return keys && values || DotNetCollections.Entries(held).All(e =>
            (keys || Accepts(DotNet.ToLispish(e.Key), key, passes))
            && (values || Accepts(DotNet.ToLispish(e.Value), value, passes)));
    }

    private static bool AcceptsMap(MapValue map, NamedType type, TypeExpr key, TypeExpr held,
        Func<SExprBase, SExprBase, bool>? passes)
    {
        if (Remembered.IsMarked(map.Items, type)) return true;
        foreach (var entry in map.Items)
            if (!Accepts(entry.Key, key, passes) || !Accepts(entry.Value, held, passes))
                return false;
        Remembered.Mark(map.Items, map.Count, type, passes);
        return true;
    }

    // A .NET type, or else the name of a record.
    private static bool AcceptsFound(SExprBase value, string name) => TypeRules.Find(name) switch
    {
        null => value is RecordValue record && record.Type.Name == name,
        { IsGenericTypeDefinition: true } open => value is DotNetObject { Value: { } held } && TypeRules.Is(held.GetType(), open),
        { } found => DotNet.IsOfType(value, found)
    };

    // Whether a declared number type is one that no other number is, so that there is a conversion to suggest.
    internal static bool TakesOnlyItsOwn(System.Type type) =>
        type == typeof(double) || type == typeof(float) || type == typeof(decimal);

    private static bool AllOf(IEnumerable<SExprBase> items, NamedType type, Func<SExprBase, SExprBase, bool>? passes) =>
        type.Arguments is not [var item] || AllOfType(items, item, passes);

    private static bool AllOfType(IEnumerable<SExprBase> items, TypeExpr item, Func<SExprBase, SExprBase, bool>? passes) =>
        items.All(i => Accepts(i, item, passes));

    private static bool Within(SExprBase value, Bound bound, Func<SExprBase, SExprBase, bool>? passes) =>
        (bound.Constraint?.Native ?? (EditorLimits.IsReading ? bound.Constraint?.Proven : null)) is { } holds
            ? holds(value, bound.Values)
        : bound.Test is null || passes is null || passes(bound.Test, value);
}
