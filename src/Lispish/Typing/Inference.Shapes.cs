namespace Lispish;

// The types that go through a call of a macro whose shape says them: what its expressions have to give, what the names it
// binds hold, what its test says in its body, and what the call gives. All of it is told from the call as written.
internal sealed partial class Inference
{
    // Instance tells apart the pairs of a list of names and values, each of which has its own type variables.
    // Let is set for what is under :let, where a name holds the value that it is written beside.
    private sealed record Slot(SExprBase Code, FormPart Part, PartType? Type, int Instance, bool Let = false);

    private sealed record ShapedCall(ShapeTyping Typing, string Name, List<Slot> Slots, List<(SExprBase Name, Slot Value)> Pairs)
    {
        public Dictionary<SExprBase, TypeExpr?> Types { get; } = new(ReferenceEqualityComparer.Instance);
    }

    private readonly Dictionary<List, ShapedCall?> _shaped = new(ReferenceEqualityComparer.Instance);

    private ShapedCall? Shaped(List call)
    {
        if (_shaped.TryGetValue(call, out var known)) return known;
        if (call.First is not Symbol head || source.ShapeOf(head) is not { Typing: { } typing } shape)
            return _shaped[call] = null;

        var shaped = new ShapedCall(typing, head.Name, [], []);
        var instances = 0;
        Walk(PartWalk.Of(call, shape), 0, let: false);
        return _shaped[call] = shaped;

        void Walk(PartWalk walk, int instance, bool let)
        {
            foreach (var item in walk)
            {
                if (item.Part == PartMatcher.Beyond) continue;
                if (item.TryGroup(out var members))
                {
                    Walk(members, instance, let || item.Part.Name == ":let");
                    continue;
                }

                var own = item.NameBoundAfter is null ? instance : ++instances;
                var slot = new Slot(item.Code, item.Part, typing.Parts.GetValueOrDefault(item.Part), own, let);
                if (item.NameBoundAfter is { } name) shaped.Pairs.Add((name, slot));
                shaped.Slots.Add(slot);
            }
        }
    }

    // Binds what the names of a call hold, to be asked for once everything is bound.
    public bool BindShaped(List call, Action<SExprBase, Func<Inferred?>> bindPattern, Action<SExprBase, SExprBase> bindValue)
    {
        if (Shaped(call) is not { } shaped) return false;
        var typing = shaped.Typing;
        foreach (var slot in shaped.Slots)
            if (slot.Type is { Kind: PartTypeKind.Binding } bound)
                bindPattern(slot.Code, () => Solved(shaped, bound.Type, slot.Instance));

        foreach (var (name, value) in shaped.Pairs)
            if (typing.Names.GetValueOrDefault(value.Part) is { } declared)
                bindPattern(name, () => Solved(shaped, declared.Type, value.Instance));
            else if (value.Let) bindValue(name, value.Code);

        return true;
    }

    // Records what a shape's test says for its body, and what the names that it introduces are.
    public void NarrowShaped(List call)
    {
        if (Shaped(call) is not { } shaped) return;
        for (var i = 0; i < shaped.Slots.Count; i++)
        {
            var slot = shaped.Slots[i];
            // A :when among names and values keeps what comes after it from what did not pass.
            if (slot.Part is { Name: ":when", Placement: PartPlacement.Option })
                foreach (var later in shaped.Slots.Skip(i + 1))
                    Say(Facts(slot.Code, true), later.Code);

            if (slot.Type is not { Kind: PartTypeKind.Body } body) continue;
            foreach (var test in shaped.Slots.Where(s => body.When is not null && s.Part.Name == body.When))
                Say(Tested(test.Code), slot.Code);
            foreach (var (name, type) in shaped.Typing.Introduces)
                if (!Reassigned.Contains(name.Name))
                    // It is declared nowhere, and the shape's own writing of it may be of another file.
                    Mark(slot.Code, name, null, new(Holds.Is, Solved(shaped, type, 0)?.Type ?? TypeExpr.Any));
        }

        // The test of a shape may be a name, of which to pass is to hold something.
        IEnumerable<(Symbol, Fact)> Tested(SExprBase test) =>
            test is Symbol name ? [(name, new(Holds.Some))] : Facts(test, true);
    }

    // What each expression of a call has to give, where the shape says.
    public IEnumerable<(SExprBase Code, string Part, TypeExpr Type)> Expected(List call)
    {
        if (Shaped(call) is not { } shaped) yield break;
        foreach (var slot in shaped.Slots)
            if (slot.Type is { Kind: PartTypeKind.Expr } expression && Read(shaped, expression.Type) is { } read)
            {
                // Matching the parts takes their types, which a type with no variable has no need of.
                var type = Unify.HasVariables(read) ? Apply(shaped, read, Match(shaped, slot.Instance, withBody: false)) : read;
                if (!type.Equals(TypeExpr.Any)) yield return (slot.Code, slot.Part.Name, type);
            }
    }

    private Inferred? Result(ShapedCall shaped)
    {
        if (shaped.Typing.Returns is not { } returns || Solved(shaped, returns, 0, withBody: true) is not { } found) return null;
        return found with { Why = $"{shaped.Name} gives {Unify.Show(found.Type)}" };
    }

    // What a call defines by a name, as a signature of the function that it makes; null if it defines none.
    public CallSignature? DefinedBy(List call, string name)
    {
        if (Shaped(call) is not { } shaped
            || shaped.Slots.FirstOrDefault(s => s.Type?.Kind == PartTypeKind.Define) is not { Type: { } defined }
            || Read(shaped, defined.Type) is not FunctionType function)
            return null;

        var bindings = Match(shaped, 0, withBody: true);
        var names = shaped.Slots.Where(s => s.Type?.Kind == PartTypeKind.Binding).Select(s => s.Code.ToSyntax()).ToList();
        var parameters = function.Parameters.Select((type, i) =>
        {
            Parameter parameter = names.Count == function.Parameters.Count ? names[i] : $"x{i + 1}";
            return parameter with { Type = Apply(shaped, type, bindings) };
        });
        return new CallSignature(name, parameters).Returning(Apply(shaped, function.Result, bindings) is var result
            && !result.Equals(TypeExpr.Any) ? result : null);
    }

    private TypeExpr? Read(ShapedCall shaped, SExprBase type)
    {
        if (!shaped.Types.TryGetValue(type, out var read))
            shaped.Types[type] = read = source.ReadType(type, shaped.Typing.Variables);
        return read;
    }

    private Inferred? Solved(ShapedCall shaped, SExprBase written, int instance, bool withBody = false)
    {
        if (Read(shaped, written) is not { } read) return null;
        var bindings = Match(shaped, instance, withBody);
        var type = Apply(shaped, read, bindings);
        if (type.Equals(TypeExpr.Any)) return null;
        var from = OriginIn(read, bindings);
        // An item of a written collection has as many items as the shortest of them.
        return new(type, from?.Why, from?.At ?? default)
            { Holding = read is TypeVariable && from is { ItemsAtLeast: > 0 } ? (from.ItemsAtLeast, type) : null };
    }

    // What the parts of a call say of the type variables, those that are written first being read first.
    private Bindings Match(ShapedCall shaped, int instance, bool withBody)
    {
        var bindings = new Bindings();
        var body = withBody ? shaped.Slots.LastOrDefault(s => s.Type?.Kind == PartTypeKind.Body) : null;
        foreach (var slot in shaped.Slots)
        {
            if (slot.Instance != instance || slot.Type is not { } typed || Read(shaped, typed.Type) is not { } wanted)
                continue;
            var given = typed.Kind switch
            {
                PartTypeKind.Expr => TypeOf(slot.Code),
                PartTypeKind.Body when ReferenceEquals(slot, body) => TypeOf(slot.Code),
                PartTypeKind.TypeName => source.ReadType(slot.Code, []) is { } named ? new(named) : null,
                _ => null
            };
            if (given is null) continue;
            if (typed.Kind == PartTypeKind.TypeName) wanted = new TypeVariable(typed.Type.ToSyntax());
            bindings.Match(wanted, given.Type, given);
        }

        return bindings;
    }

    private static TypeExpr Apply(ShapedCall shaped, TypeExpr type, Bindings bindings) =>
        TypeSubstitution.Of(type, v => bindings[v.Name]?.Type ?? (Left(shaped, v.Name) ? TypeExpr.Nil : TypeExpr.Any));

    // Whether the shape has parts that would say what a variable is, and the call has written none of them.
    private static bool Left(ShapedCall shaped, string variable)
    {
        return shaped.Typing.Parts.Values.Concat(shaped.Typing.Names.Values).Any(Mentions)
               && !shaped.Slots.Any(s => s.Type is { } type && Mentions(type));

        bool Mentions(PartType type) => ShapeTyping.Mentions(type.Type, name => name == variable);
    }
}
