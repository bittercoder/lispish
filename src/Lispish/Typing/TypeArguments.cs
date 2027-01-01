using System.Runtime.CompilerServices;

namespace Lispish;

// Whether a value of a generic union holds what its type arguments say, all the way down. Nodes are walked on a stack of
// their own, so a deep value needs none of the thread's, and each is marked with the arguments it was found to fit.
internal static class TypeArguments
{
    [ThreadStatic] private static long _nodesChecked;

    /// <summary>How many records this thread has looked into, for tests to count.</summary>
    internal static long NodesChecked => _nodesChecked;

    // The fields that depend on the arguments, for each case, by the arguments themselves.
    private static readonly ConditionalWeakTable<IReadOnlyList<TypeExpr>,
        System.Collections.Concurrent.ConcurrentDictionary<RecordType, (int Index, TypeExpr Type)[]>> Plans = [];

    // The unions whose fields are being asked about, which a union that holds itself in a collection comes back to.
    [ThreadStatic] private static HashSet<TypeDef>? _asking;

    private sealed record Trail(Trail? Before, PathStep Step);

    public static bool Accepts(RecordValue value, IReadOnlyList<TypeExpr> arguments, Func<SExprBase, SExprBase, bool>? passes) =>
        AllowAnything(arguments)
        || value.CheckedFor is { } marked && Covers(marked, arguments)
        || CaseFits(value, arguments) && Walk(value, arguments, passes, found: null);

    // Whether the value's case can be of the instance, where it says which it makes.
    private static bool CaseFits(RecordValue value, IReadOnlyList<TypeExpr> arguments) =>
        value.Type.Sum is not { } sum || sum.Case(value.Type.Name) is not { } made || SumTypes.CanBe(sum, made, arguments);

    // Each thing held that does not fit, and the way to it.
    public static IReadOnlyList<Mismatch> Find(RecordValue value, IReadOnlyList<TypeExpr> arguments,
        Func<SExprBase, SExprBase, bool>? passes)
    {
        var found = new System.Collections.Generic.List<Mismatch>();
        // A case that is of another instance is wrong as it stands, not for what it holds.
        if (CaseFits(value, arguments)) Walk(value, arguments, passes, found);
        return found;
    }

    /// <summary>The union that a field's type, as its declaration writes it, is of, or null.</summary>
    public static TypeDefUse? SumOf(TypeExpr type) =>
        type is NamedType { Declared: { Definition.Kind: TypeDefKind.Sum } use } ? use : null;

    // The union that a type applies to arguments, and what to, however the type came to be.
    public static (TypeDef? Definition, IReadOnlyList<TypeExpr> Arguments) Applied(TypeExpr type) =>
        type is DeclaredType declared ? (declared.Declared?.Definition, declared.Arguments)
        : SumOf(type) is { } use ? (use.Definition, use.Arguments)
        : (null, []);

    public static bool IsOf(SExprBase value, TypeDefUse use) =>
        value is RecordValue { Type.Sum: { } sum } record && sum.Equals(use.Definition)
        && (use.CaseName is null || record.Type.Name == use.CaseName)
        && (use.Arguments.Count == 0 || CaseFits(record, use.Arguments));

    // As the fields of a generic union are when a value of it is made, which leaves nothing to walk down for.
    internal static bool AllowAnything(IReadOnlyList<TypeExpr> arguments) => arguments.All(a => a.Equals(TypeExpr.Any));

    // One thing to check: a value against a type, or, where there is no type, what a record holds. Own is for the bounds or
    // the test of a type whose value has already been checked against what they are put on.
    private readonly record struct Goal(
        SExprBase Value, TypeExpr? Type, IReadOnlyList<TypeExpr> Arguments, Trail? Trail, bool Own = false);

    // Goals of which all must hold, or, for a choice, any one.
    private sealed class Frame(Goal of, System.Collections.Generic.List<Goal> goals, bool any = false, bool ordered = false)
    {
        // Whether a goal is only for a value that has met those before it, as a test is.
        public bool Ordered => ordered;
        public Goal Of => of;
        public System.Collections.Generic.List<Goal> Goals => goals;
        public bool Any => any;
        public int Next { get; set; }
        // Set once a goal gives the answer that one is enough for: that it holds, for a choice, and else that it does not.
        public bool Decided { get; set; }
    }

    // Whether all that the value holds fits. Without somewhere to put what does not, it stops at the first.
    private static bool Walk(RecordValue root, IReadOnlyList<TypeExpr> arguments,
        Func<SExprBase, SExprBase, bool>? passes, System.Collections.Generic.List<Mismatch>? found)
    {
        var frames = new Stack<Frame>();
        // The records looked into: what each was found to be, and whether what was wrong in it has been reported.
        var seen = new Dictionary<RecordValue, (IReadOnlyList<TypeExpr> Arguments, bool Fits, bool Reported)>(
            ReferenceEqualityComparer.Instance);
        // False once something is met whose answer can change, after which nothing is marked.
        var lasting = true;
        // How many choices are being tried, inside which nothing is reported, as another choice may do.
        var trying = 0;
        var result = Start(new(root, null, arguments, null));
        while (frames.TryPeek(out var frame))
        {
            if (result is { } last)
            {
                if (last == frame.Any) frame.Decided = true;
                result = null;
            }

            var settled = frame.Decided && (frame.Any || frame.Ordered || found is null || trying > 0);
            if (!settled && frame.Next < frame.Goals.Count)
            {
                result = Start(frame.Goals[frame.Next++]);
                continue;
            }

            frames.Pop();
            var fits = frame.Any == frame.Decided;
            if (frame.Any)
            {
                trying--;
                if (!fits) Report(frame.Of);
            }

            if (frame.Of is { Type: null, Value: RecordValue done })
                seen[done] = (frame.Of.Arguments, fits, trying == 0);
            result = fits;
        }

        if (result == true && lasting)
            foreach (var (node, known) in seen)
                if (known.Fits)
                    node.CheckedFor = known.Arguments;
        return result == true;

        // The answer for a goal that needs no looking into; otherwise null, with a frame for what it needs.
        bool? Start(Goal goal)
        {
            var (value, type, applied, trail, own) = goal;
            if (own)
            {
                lasting = lasting && Remembered.Keeps(type!, passes);
                return TypeRules.AcceptsOwn(value, type!, passes) || Report(goal);
            }

            if (type is null) return Into(goal);
            if (type is UnionType union)
            {
                if (value is NilValue && union.Choices.Contains(TypeExpr.Nil)) return true;
                type = OnlyChoice(value, union);
                goal = goal with { Type = type };
            }

            if (SumOf(type) is { } use && IsOf(value, use))
                return AllowAnything(use.Arguments) ? true : Start(new(value, null, use.Arguments, trail));

            if (HoldsSum(type))
                switch (value, type)
                {
                    case (_, UnionType choices):
                        trying++;
                        return Push(new(goal, [.. choices.Choices.Select(c => goal with { Type = c })], any: true));
                    case (_, IntersectionType all):
                        return Push(new(goal, [.. all.All.Select(t => goal with { Type = t })]));
                    case (_, BoundedType bounded):
                        return Push(new(goal, [goal with { Type = bounded.Type }, goal with { Own = true }], ordered: true));
                    case (_, WhereType where):
                        return Push(new(goal, [goal with { Type = where.Type }, goal with { Own = true }], ordered: true));
                    case (MapValue map, ShapeType shape):
                        // Accepts would look into the entries before the missing one, a frame for each level.
                        if (shape.Entries.Any(e => !e.Optional && !map.Items.ContainsKey(new KeywordValue(e.Key))))
                            return Report(goal);
                        var entries = new System.Collections.Generic.List<Goal>();
                        foreach (var entry in shape.Entries)
                        {
                            var key = new KeywordValue(entry.Key);
                            if (map.Items.TryGetValue(key, out var has))
                                entries.Add(new(has, entry.Type, applied, Step(trail, new(0, key))));
                        }

                        return Push(new(goal, entries));
                    case (RecordValue { Type.Sum: not null }, DeclaredType { Arguments.Count: > 0 } declared)
                        when declared.Record is { } record
                            ? ((RecordValue)value).Type == record
                            : passes?.Invoke(declared.Test!, value) ?? true:
                        lasting = lasting && declared.Protocol is null;
                        return AllowAnything(declared.Arguments) || Start(new(value, null, declared.Arguments, trail)) is not false;
                    default:
                        if (ItemsOf(goal) is { } items) return Push(new(goal, items));
                        break;
                }

            lasting = lasting && Remembered.Keeps(type, passes);
            return TypeRules.Accepts(value, type, passes) || Report(goal);
        }

        bool? Into(Goal goal)
        {
            var node = (RecordValue)goal.Value;
            var applied = goal.Arguments;
            if (node.CheckedFor is { } marked && Covers(marked, applied)) return true;
            // A record that was wrong while a choice was tried is looked into again, to report what is wrong in it.
            if (seen.TryGetValue(node, out var already) && Covers(already.Arguments, applied)
                && (already.Fits || already.Reported || found is null || trying > 0))
                return already.Fits;
            _nodesChecked++;
            var plan = Plan(node.Type, applied);
            var fields = new System.Collections.Generic.List<Goal>(plan.Length);
            foreach (var (index, field) in plan)
                fields.Add(new(node.Values[index], field, applied,
                    Step(goal.Trail, new(index) { Field = node.Type.Fields[index] })));
            return Push(new(goal, fields));
        }

        bool? Push(Frame frame)
        {
            frames.Push(frame);
            return null;
        }

        bool Report(Goal goal)
        {
            if (trying == 0) found?.Add(Refused(goal.Value, goal.Type!, goal.Trail));
            return false;
        }

        Trail? Step(Trail? before, PathStep step) => found is null ? null : new(before, step);

        // Items are walked here too, so that a value that holds others of its type in a collection needs no stack either.
        System.Collections.Generic.List<Goal>? ItemsOf(Goal goal)
        {
            var (value, type, applied, trail, _) = goal;
            var held = new System.Collections.Generic.List<Goal>();
            void Add(SExprBase each, TypeExpr of, PathStep step) => held.Add(new(each, of, applied, Step(trail, step)));
            switch (value, type)
            {
                case (List list, NamedType { Name: "List" or "Seq", Arguments: [var of] }):
                    var at = 0;
                    foreach (var each in list) Add(each, of, new(at++));
                    break;
                case (VectorValue vector, NamedType { Name: "Vector" or "Seq", Arguments: [var of] }):
                    for (var i = 0; i < vector.Items.Length; i++) Add(vector.Items[i], of, new(i));
                    break;
                case (SetValue set, NamedType { Name: "Set", Arguments: [var of] }):
                    foreach (var each in set.Items) Add(each, of, new(-1));
                    break;
                case (MapValue map, NamedType { Name: "Map", Arguments: [var key, var of] }):
                    foreach (var entry in map.Items)
                    {
                        Add(entry.Key, key, new(0, entry.Key, IsKey: true));
                        Add(entry.Value, of, new(0, entry.Key));
                    }

                    break;
                case (VectorValue vector, TupleType tuple) when vector.Items.Length == tuple.Items.Count:
                    for (var i = 0; i < vector.Items.Length; i++) Add(vector.Items[i], tuple.Items[i], new(i));
                    break;
                default:
                    return null;
            }

            return held;
        }
    }

    // The one choice that the value can be of, where that can be told without looking into it; else all of them.
    private static TypeExpr OnlyChoice(SExprBase value, UnionType union)
    {
        TypeExpr? only = null;
        var candidates = 0;
        var allSums = true;
        foreach (var choice in union.Choices)
        {
            if (choice is NamedType { Name: "nil" }) continue;
            var use = SumOf(choice);
            allSums &= use is not null;
            if (use is not null && !IsOf(value, use)) continue;
            only = choice;
            candidates++;
        }

        // (or T nil) has one choice for any other value, whatever T is.
        var optional = union.Choices is [NamedType { Name: "nil" }, _] or [_, NamedType { Name: "nil" }];
        return candidates == 1 && (allSums || optional) ? only! : union;
    }

    private static bool HoldsSum(TypeExpr type) => SumOf(type) is not null || type switch
    {
        NamedType named => named.Arguments.Any(HoldsSum),
        UnionType union => union.Choices.Any(HoldsSum),
        TupleType tuple => tuple.Items.Any(HoldsSum),
        IntersectionType all => all.All.Any(HoldsSum),
        ShapeType shape => shape.Entries.Any(e => HoldsSum(e.Type)),
        BoundedType bounded => HoldsSum(bounded.Type),
        WhereType where => HoldsSum(where.Type),
        DeclaredType declared => declared.Arguments.Count > 0,
        _ => false
    };

    private static Mismatch Refused(SExprBase value, TypeExpr type, Trail? trail)
    {
        var path = new System.Collections.Generic.List<PathStep>();
        for (; trail is not null; trail = trail.Before) path.Add(trail.Step);
        path.Reverse();
        return new(Trouble.Wrong, path, value, type);
    }

    private static bool Covers(IReadOnlyList<TypeExpr> marked, IReadOnlyList<TypeExpr> asked) =>
        ReferenceEquals(marked, asked)
        || marked.Count == asked.Count && marked.Zip(asked).All(p => Remembered.Covers(p.First, p.Second));

    private static (int Index, TypeExpr Type)[] Plan(RecordType record, IReadOnlyList<TypeExpr> arguments) =>
        Plans.GetOrCreateValue(arguments).GetOrAdd(record, static (record, arguments) =>
        {
            var sum = record.Sum!;
            var made = sum.Case(record.Name)!;
            var fields = made.Fields;
            var bound = SumTypes.Solve(sum, made, arguments) ?? [];
            return
            [
                .. fields.Select((f, i) => (Index: i, f.Type))
                    .Where(f => Depends(f.Type))
                    .Select(f => (f.Index, Type: Reused(TypeSubstitution.Of(f.Type, v => bound.GetValueOrDefault(v.Name)), arguments)))
                    .Where(f => !f.Type.Equals(TypeExpr.Any))
            ];
        }, arguments);

    // The same arguments as before are the same list, so that going down a value makes one plan rather than one a level.
    private static TypeExpr Reused(TypeExpr type, IReadOnlyList<TypeExpr> arguments) =>
        type is UnionType union ? new UnionType([.. union.Choices.Select(c => Reused(c, arguments))])
        : SumOf(type) is { } use && Covers(use.Arguments, arguments) && Covers(arguments, use.Arguments)
            ? type.Declaring(use with { Arguments = arguments })
            : type;

    // Whether what a field takes varies with the arguments, or applies a union, which making the value need not have checked.
    private static bool Depends(TypeExpr type) =>
        type is TypeVariable
        || type.Declared is { Arguments.Count: > 0 }
        || type switch
        {
            NamedType named => named.Arguments.Any(Depends),
            UnionType union => union.Choices.Any(Depends),
            IntersectionType all => all.All.Any(Depends),
            TupleType tuple => tuple.Items.Any(Depends),
            ShapeType shape => shape.Entries.Any(e => Depends(e.Type)),
            BoundedType bounded => Depends(bounded.Type),
            WhereType where => Depends(where.Type),
            _ => false
        };

    // Whether the answer for a value of a generic union can never change: the arguments and what the fields hold cannot.
    public static bool Keeps(TypeDef sum, IReadOnlyList<TypeExpr> arguments, Func<SExprBase, SExprBase, bool>? passes)
    {
        if (!arguments.All(a => Remembered.Keeps(a, passes))) return false;
        var asking = _asking ??= [];
        if (!asking.Add(sum)) return true;
        try
        {
            return sum.Cases.SelectMany(c => c.Fields).Where(f => Depends(f.Type)).All(f => Remembered.Keeps(f.Type, passes));
        }
        finally
        {
            asking.Remove(sum);
        }
    }
}
