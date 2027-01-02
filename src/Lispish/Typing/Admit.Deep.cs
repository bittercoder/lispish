namespace Lispish;

// Whether a value of a generic union holds what its type arguments say, all the way down. Nodes are walked on a stack of
// their own, so a deep value needs none of the thread's, and each is marked with the arguments it was found to fit.
internal static partial class Admit
{
    [ThreadStatic] private static long _nodesChecked;

    /// <summary>How many records this thread has looked into, for tests to count.</summary>
    internal static long NodesChecked => _nodesChecked;

    private sealed record Trail(Trail? Before, PathStep Step);

    private static bool AcceptsArguments(RecordValue value, IReadOnlyList<TypeExpr> arguments, Func<SExprBase, SExprBase, bool>? passes) =>
        TypeArguments.AllowAnything(arguments)
        || value.CheckedFor is { } marked && TypeArguments.Covers(marked, arguments)
        || TypeArguments.CaseFits(value, arguments) && Walk(value, arguments, passes, found: null);

    // Each thing held that does not fit, and the way to it.
    private static IReadOnlyList<Mismatch> FieldRefusals(RecordValue value, IReadOnlyList<TypeExpr> arguments,
        Func<SExprBase, SExprBase, bool>? passes)
    {
        var found = new System.Collections.Generic.List<Mismatch>();
        // A case that is of another instance is wrong as it stands, not for what it holds.
        if (TypeArguments.CaseFits(value, arguments)) Walk(value, arguments, passes, found);
        return found;
    }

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
            var (value, type, _, trail, own) = goal;
            if (own)
            {
                lasting = lasting && Remembered.Keeps(type!, passes);
                return AcceptsOwn(value, type!, passes) || Report(goal);
            }

            if (type is null) return Into(goal);
            if (type is UnionType union)
            {
                if (value is NilValue && union.Choices.Contains(TypeExpr.Nil)) return true;
                type = TypeArguments.OnlyChoice(value, union);
                goal = goal with { Type = type };
            }

            if (TypeArguments.SumOf(type) is { } use && TypeArguments.IsOf(value, use))
                return TypeArguments.AllowAnything(use.Arguments) ? true : Start(new(value, null, use.Arguments, trail));

            if (TypeArguments.HoldsSum(type))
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
                        return Push(new(goal, Goals(goal, ShapeParts(map, shape))));
                    case (RecordValue { Type.Sum: not null }, RunType { Arguments.Count: > 0 } declared)
                        when IsOfDeclared(value, declared, passes):
                        lasting = lasting && declared is not DeclaredProtocol;
                        return TypeArguments.AllowAnything(declared.Arguments) || Start(new(value, null, declared.Arguments, trail)) is not false;
                    default:
                        if (ItemsOf(goal) is { } items) return Push(new(goal, items));
                        break;
                }

            lasting = lasting && Remembered.Keeps(type, passes);
            return Accepts(value, type, passes) || Report(goal);
        }

        bool? Into(Goal goal)
        {
            var node = (RecordValue)goal.Value;
            var applied = goal.Arguments;
            if (node.CheckedFor is { } marked && TypeArguments.Covers(marked, applied)) return true;
            // A record that was wrong while a choice was tried is looked into again, to report what is wrong in it.
            if (seen.TryGetValue(node, out var already) && TypeArguments.Covers(already.Arguments, applied)
                && (already.Fits || already.Reported || found is null || trying > 0))
                return already.Fits;
            _nodesChecked++;
            var plan = TypeArguments.Plan(node.Type, applied);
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
            if (trying == 0) found?.Add(Wrong(goal.Value, goal.Type!, goal.Trail));
            return false;
        }

        Trail? Step(Trail? before, PathStep step) => found is null ? null : new(before, step);

        // Items are walked here too, so that a value that holds others of its type in a collection needs no stack either.
        System.Collections.Generic.List<Goal>? ItemsOf(Goal goal)
        {
            var parts = (goal.Value, goal.Type) switch
            {
                (List list, _) => ItemParts("List", list, goal.Type!),
                (VectorValue vector, _) => ItemParts("Vector", vector.Items, goal.Type!),
                (SetValue set, NamedType { Name: "Set" }) => ItemParts("Set", set.Items, goal.Type!),
                (MapValue map, NamedType { Name: "Map", Arguments: [var key, var of] }) => EntryParts(map.Items.Select(e => (e.Key, e.Value)), key, of),
                (DotNetObject, NamedType { Name: DictionaryTypes.Name, Arguments: [var key, var of] })
                    when DictionaryTypes.IsHeld(goal.Value, out var held) => EntryParts(DictionaryTypes.Entries(held), key, of),
                _ => null
            };
            return parts is null ? null : Goals(goal, parts);
        }

        System.Collections.Generic.List<Goal> Goals(Goal goal, IEnumerable<Part> parts)
        {
            var held = new System.Collections.Generic.List<Goal>();
            foreach (var part in parts) held.Add(new(part.Value, part.Type, goal.Arguments, Step(goal.Trail, part.Step)));
            return held;
        }
    }

    private static Mismatch Wrong(SExprBase value, TypeExpr type, Trail? trail)
    {
        var path = new System.Collections.Generic.List<PathStep>();
        for (; trail is not null; trail = trail.Before) path.Add(trail.Step);
        path.Reverse();
        return new(Trouble.Wrong, path, value, type);
    }
}
