namespace Lispish;

/// <summary>Whether a value of one type can go where another is asked for.</summary>
internal enum Fit
{
    /// <summary>None can, so it is an error before running.</summary>
    Never,

    /// <summary>Some can, so it is checked when the value arrives.</summary>
    Checked,

    /// <summary>Every one can.</summary>
    Always
}

/// <summary>A type as .NET sees it, and the facts that only Lispish knows.</summary>
internal sealed record CarriedType(System.Type Carrier, bool AllowsNil, TypeExpr Facts);

// The one rule of what converts to what, asked by checks before running and at run time alike. A value of a .NET type is
// held to what a .NET call would take.
internal static class TypeRules
{
    // How many bits of whole number each holds, so that a narrower one is known to fit a wider.
    private static readonly Dictionary<string, int> Whole = new(StringComparer.Ordinal)
    {
        ["Byte"] = 8, ["Int16"] = 16, ["Int32"] = 32, ["Int64"] = 64, ["Integer"] = int.MaxValue, ["BigInteger"] = int.MaxValue
    };

    private static readonly HashSet<string> Fractional = ["Single", "Double", "Decimal", "Ratio"];

    internal static readonly HashSet<string> Sequences = ["List", "Vector", "Set", "Map", "LazySeq", "Array", "Seq"];

    public static CarriedType Carry(TypeExpr type)
    {
        var allowsNil = Accepts(NilValue.Instance, type);
        var carrier = type switch
        {
            NamedType named => Find(named.Name) ?? typeof(object),
            BoundedType bounded => Carry(bounded.Type).Carrier,
            WhereType where => Carry(where.Type).Carrier,
            ValuesType values => values.Values.Select(v => CarrierOf(v.Value)).Distinct().ToList() is [var one] ? one : typeof(object),
            ShapeType => typeof(MapValue),
            IntersectionType all => Carrying(all),
            FunctionType => typeof(object),
            UnionType union => union.Choices.Where(c => !c.Equals(TypeExpr.Nil)).ToList() is [var one] ? Carry(one).Carrier : typeof(object),
            _ => typeof(object)
        };
        if (type is UnionType && carrier == typeof(void)) carrier = typeof(object);
        else if (type is UnionType && allowsNil && carrier.IsValueType && Nullable.GetUnderlyingType(carrier) is null)
            carrier = typeof(Nullable<>).MakeGenericType(carrier);
        return new CarriedType(carrier, allowsNil, type);
    }

    // The class, where one is asked for, else the first interface.
    private static System.Type Carrying(IntersectionType all)
    {
        var carriers = all.All.Select(t => Carry(t).Carrier).Where(c => c != typeof(object)).ToList();
        return carriers.FirstOrDefault(c => !c.IsInterface) ?? carriers.FirstOrDefault() ?? typeof(object);
    }

    /// <summary>
    /// Whether the value is of the type. <paramref name="passes"/> runs a test that was written, as of where; without it,
    /// such a test is taken to pass.
    /// </summary>
    public static bool Accepts(SExprBase value, TypeExpr type, Func<SExprBase, SExprBase, bool>? passes = null) => type switch
    {
        _ when TypeArguments.SumOf(type) is { } use => TypeArguments.IsOf(value, use)
            && (use.Arguments.Count == 0 || TypeArguments.Accepts((RecordValue)value, use.Arguments, passes)),
        NamedType named => AcceptsNamed(value, named, passes),
        DeclaredType declared => (declared.Record is { } own
            ? value is RecordValue made && made.Type == own
            : passes?.Invoke(declared.Test!, value) ?? true)
            && (declared.Arguments.Count == 0 || value is not RecordValue { Type.Sum: not null } applied
                || TypeArguments.Accepts(applied, declared.Arguments, passes)),
        UnionType union => union.Choices.Any(c => Accepts(value, c, passes)),
        IntersectionType all => all.All.All(c => Accepts(value, c, passes)),
        ValuesType values => values.Open || values.Has(value),
        BoundedType bounded => Accepts(value, bounded.Type, passes) && bounded.Bounds.All(b => Within(value, b, passes)),
        WhereType where => Accepts(value, where.Type, passes) && (passes?.Invoke(where.Test, value) ?? true),
        ShapeType shape => value is MapValue map && shape.Entries.All(e =>
            map.Items.TryGetValue(new KeywordValue(e.Key), out var held) ? Accepts(held, e.Type, passes) : e.Optional),
        TupleType tuple => Items(value) is { } items && items.Count() == tuple.Items.Count
            && items.Zip(tuple.Items).All(p => Accepts(p.First, p.Second, passes)),
        FunctionType => Evaluator.IsCallable(value),
        RecordStaticType known => value is RecordValue made && made.Type.Name == known.Name,
        TypeVariable variable => variable.Constraints.Count == 0
            || value is not NilValue && variable.Constraints.All(c => Meets(CarrierOf(value), c)),
        _ => true
    };

    // The bounds or the test of a type, for a value already found to be of what they are put on.
    internal static bool AcceptsOwn(SExprBase value, TypeExpr type, Func<SExprBase, SExprBase, bool>? passes) => type switch
    {
        BoundedType bounded => bounded.Bounds.All(b => Within(value, b, passes)),
        WhereType where => passes?.Invoke(where.Test, value) ?? true,
        _ => true
    };

    // The .NET type that a constraint such as System.IComparable<A> names, generic where it takes arguments.
    public static bool TryFindConstraint(string constraint, out System.Type found)
    {
        var bare = constraint.Split('<')[0];
        var arity = constraint.Contains('<') ? constraint.Count(c => c == ',') + 1 : 0;
        return DotNet.TryFindType(arity == 0 ? bare : $"{bare}<{new string(',', arity - 1)}>", out found);
    }

    // Whether values of a .NET type are of what a constraint names; so where nothing has the name.
    public static bool Meets(System.Type held, string constraint) =>
        !TryFindConstraint(constraint, out var wanted)
        || (wanted.IsGenericTypeDefinition ? Is(held, wanted) : wanted.IsAssignableFrom(held));

    public static Fit Between(TypeExpr from, TypeExpr to)
    {
        if (from.Equals(to) || to.Equals(TypeExpr.Any)) return Fit.Always;
        switch (from, to)
        {
            // A case of a union is a value of it, however the union is named.
            case (DeclaredType { Record.Union.Name: var union }, DeclaredType { Record: null } asked)
                when union == asked.ToString().Split('/')[^1]:
                return Fit.Always;
            case (UnionType union, _):
                return Either(union.Choices.Select(c => Between(c, to)));
            // What the values are is known, so each is asked as it would be when it arrives.
            case (ValuesType { Open: false } values, _):
                var each = Either(values.Values.Select(v => Accepts(v.Value, to) ? Fit.Always : Fit.Never));
                // A test is not run here, so what has one is never certain to fit.
                return CallSignature.IsTested(to) ? AtBest(each) : each;
            case (_, UnionType union):
                return union.Choices.Max(c => Between(from, c));
            case (_, IntersectionType all):
                return all.All.Min(c => Between(from, c));
            case (IntersectionType all, _):
                return all.All.Max(c => Between(c, to));
            case (NamedType { Name: "Any" }, _):
                return Fit.Checked;
            case (BoundedType bounded, _):
                return Between(bounded.Type, to);
            case (WhereType where, _):
                return Between(where.Type, to);
            case (_, BoundedType bounded):
                return AtBest(Between(from, bounded.Type));
            case (_, WhereType where):
                return AtBest(Between(from, where.Type));
            case (_, ValuesType values):
                if (values.Open) return Fit.Always;
                var carrier = Carry(from).Carrier;
                return values.Values.Any(v => carrier.IsAssignableFrom(CarrierOf(v.Value))) ? Fit.Checked : Fit.Never;
            case (TupleType held, TupleType asked):
                return held.Items.Count != asked.Items.Count ? Fit.Never
                    : held.Items.Zip(asked.Items).Select(p => Between(p.First, p.Second)).DefaultIfEmpty(Fit.Always).Min();
            case (NamedType named, ShapeType):
                return named.Name is "Map" or "Object" ? Fit.Checked : Fit.Never;
            case (ShapeType held, ShapeType asked):
                return asked.Entries.Min(e => held.Entries.FirstOrDefault(h => h.Key == e.Key) is { } has
                    ? has.Optional && !e.Optional ? AtBest(Between(has.Type, e.Type)) : Between(has.Type, e.Type)
                    : e.Optional ? Fit.Always : Fit.Checked);
            case (ShapeType, NamedType named):
                return named.Name is "Map" or "Object" && named.Arguments.Count == 0 ? Fit.Always
                    : named.Name is "Map" ? Fit.Checked : Fit.Never;
            case (NamedType held, NamedType asked):
                return BetweenNamed(held, asked);
            default:
                return Fit.Checked;
        }
    }

    private static System.Type CarrierOf(SExprBase value) => DotNet.Natural(value)?.GetType() ?? value.GetType();

    private static Fit AtBest(Fit fit) => fit == Fit.Never ? Fit.Never : Fit.Checked;

    private static Fit Either(IEnumerable<Fit> fits)
    {
        var all = fits.Distinct().ToList();
        return all is [var one] ? one : Fit.Checked;
    }

    private static Fit BetweenNamed(NamedType from, NamedType to)
    {
        if (from.Name == "nil" || from.Name == "Nothing") return Fit.Never;
        if (to.Name == "Object") return Fit.Always;
        if (Whole.TryGetValue(from.Name, out var bits))
        {
            if (Whole.TryGetValue(to.Name, out var room)) return bits <= room ? Fit.Always : Fit.Checked;
            if (to.Name is "Number" or "Single" or "Double" or "Decimal" or "Ratio") return Fit.Always;
        }

        // These are not .NET types, so what .NET would take for their carriers says nothing.
        var mayBe = from.Name == "Object" || Find(from.Name) is null ? Fit.Checked : Fit.Never;
        if (to.Name == "nil") return Fit.Never;
        if (to.Name == "Number") return Fractional.Contains(from.Name) ? Fit.Always : mayBe;
        if (to.Name == "Seq" && !Sequences.Contains(from.Name)) return mayBe;
        if (Fractional.Contains(from.Name) && Whole.ContainsKey(to.Name)) return Fit.Never;

        if (from.Name == to.Name || to.Name == "Seq" && Sequences.Contains(from.Name))
        {
            if (to.Arguments.Count == 0) return Fit.Always;
            return from.Arguments.Count != to.Arguments.Count ? Fit.Checked
                : from.Arguments.Zip(to.Arguments).Min(p => Between(p.First, p.Second));
        }

        return Unrelated(from, to);
    }

    // As .NET has it. Nothing is certain of a name that is not a .NET type, such as a record's.
    private static Fit Unrelated(NamedType from, NamedType to)
    {
        if (Find(from.Name) is not { } held || Find(to.Name) is not { } asked) return Fit.Checked;
        if (asked.IsAssignableFrom(held)) return Fit.Always;
        return held.IsAssignableFrom(asked) || asked.IsInterface && !held.IsSealed || held.IsInterface && !asked.IsSealed
            ? Fit.Checked
            : Fit.Never;
    }

    private static System.Type? Find(string name) =>
        BuiltInType.All.GetValueOrDefault(name)?.Carrier ?? (DotNet.TryFindType(name, out var type) ? type : null);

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
        "Array" when type.Arguments.Count > 0 => value is DotNetObject { Value: System.Array } && AllOf(Items(value)!, type, passes),
        "Set" => value is SetValue set && (type.Arguments is not [var item]
            || Remembered.Whole(set.Items, set.Count, type, passes, () => AllOf(set.Items, type, passes))),
        // A lazy sequence is not run to see what is in it.
        "LazySeq" => value is LazySeq,
        // What is walked without a list of its items is not run to see what is in it.
        "Seq" => type.Arguments is [var item] && value is ISequence sequence && Lispish.Sequences.IsSequence(value)
            ? Remembered.Sequence(sequence, item, passes)
            : Items(value) is { } items ? AllOf(items, type, passes)
            : IsWalkedOnce(value) || type.Arguments.Count == 0 && Evaluator.IsSeqable(value),
        "Map" => value is MapValue map && (type.Arguments is not [var key, var held]
            || Remembered.Whole(map.Items, map.Count, type, passes,
                () => map.Items.All(e => Accepts(e.Key, key, passes) && Accepts(e.Value, held, passes)))),
        "Function" => Evaluator.IsCallable(value),
        "Atom" => value is AtomCell,
        "TRef" => value is TRefCell,
        "Pid" => value is PidValue,
        "Ref" => value is RefValue,
        "Chan" => value is ChanValue,
        "Agent" => value is AgentCell,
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

    // A .NET type, or else the name of a record.
    private static bool AcceptsFound(SExprBase value, string name) => Find(name) switch
    {
        null => value is RecordValue record && record.Type.Name == name,
        { IsGenericTypeDefinition: true } open => value is DotNetObject { Value: { } held } && Is(held.GetType(), open),
        { } found => DotNet.TryConvert(value, found, out _)
    };

    private static bool AllOf(IEnumerable<SExprBase> items, NamedType type, Func<SExprBase, SExprBase, bool>? passes) =>
        type.Arguments is not [var item] || items.All(i => Accepts(i, item, passes));

    // Whether a type is, derives from or implements a generic definition.
    internal static bool Is(System.Type type, System.Type definition) =>
        type.GetInterfaces().Prepend(type).Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition)
        || type.BaseType is { } parent && Is(parent, definition);

    private static bool IsWalkedOnce(SExprBase value) =>
        value is LazySeq || value is DotNetObject { Value: System.Collections.IEnumerable held } && !IsCollection(held);

    // A HashSet is a collection only by its generic interfaces.
    private static bool IsCollection(object value) => value is System.Collections.ICollection
        || value.GetType().GetInterfaces().Any(i => i.IsGenericType
            && (i.GetGenericTypeDefinition() == typeof(ICollection<>) || i.GetGenericTypeDefinition() == typeof(IReadOnlyCollection<>)));

    // The items of what can be walked without making or using up anything, which a lazy sequence cannot.
    internal static IEnumerable<SExprBase>? Items(SExprBase value) => value switch
    {
        DotNetObject { Value: System.Collections.IEnumerable held and not System.Collections.IDictionary } when IsCollection(held) =>
            held.Cast<object?>().Select(DotNet.ToLispish),
        List list => list,
        VectorValue vector => vector.Items,
        SetValue set => set.Items,
        ConsSequence or VectorTail when Remembered.IsMade((ISequence)value) => Lispish.Sequences.Items(value),
        _ => null
    };

    // A sequence that is made as it is walked has no length until it has been.
    internal static int? LengthOf(SExprBase value) => IsWalkedOnce(value) ? null : value switch
    {
        StringValue text => text.Value.Length,
        MapValue map => map.Count,
        DotNetObject { Value: System.Collections.ICollection held } => held.Count,
        _ => Items(value)?.Count() ?? 0
    };

    private static bool Within(SExprBase value, Bound bound, Func<SExprBase, SExprBase, bool>? passes) =>
        (bound.Constraint?.Native ?? (EditorLimits.IsReading ? bound.Constraint?.Proven : null)) is { } holds
            ? holds(value, bound.Values)
        : bound.Test is null || passes is null || passes(bound.Test, value);
}
