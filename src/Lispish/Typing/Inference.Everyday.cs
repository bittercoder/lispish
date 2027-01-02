namespace Lispish;

// The types of what is written every day and declared nowhere: names that go round a loop or live in an atom, what a
// pattern takes apart, and what apply and nth give.
internal sealed partial class Inference
{
    private const int Rounds = 4;

    // What is taken to be the type of code while a loop or an atom is worked out.
    private readonly Dictionary<SExprBase, Inferred> _given = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<int, Func<Inferred?>> _cells = [];

    private readonly Dictionary<int, Inferred?> _cellTypes = [];

    // What has been worked out on an assumption, which is forgotten with it.
    private List<int>? _probedBindings;

    private void Report(string message, SourcePosition at, string label, Inferred origin, string hint,
        Question raised = Question.NeverFits, string? headline = null)
    {
        if (_probedBindings is null) source.Report(message, at, label, origin, hint, raised, headline);
    }

    private void MayLackKey(string message, SourcePosition at, string label, Inferred origin, string hint)
    {
        if (_probedBindings is null) source.MayLackKey(message, at, label, origin, hint);
    }

    // What is judged on an assumption is not one of the check's judgements.
    private Question? Raises(SExprBase site, TypeExpr given, TypeExpr wanted, bool fromLookup = false,
        bool declared = false) =>
        _probedBindings is null ? source.Raises(site, given, wanted, fromLookup, declared)
        : Relations.Refuses(given, wanted) ? Question.NeverFits
        : null;

    private void UnknownColumn(string message, SourcePosition at, string label, string hint, string name,
        IReadOnlyList<string> near, Inferred origin)
    {
        if (_probedBindings is null) source.UnknownColumn(message, at, label, hint, name, near, origin);
    }

    // Calls are typed afresh, as one that is being worked out further out is not yet known there.
    public T Assuming<T>(Func<T> work)
    {
        // A name that is being worked out outside is worked out afresh here, under what is assumed.
        var (calls, bindings, working) = (_calls, _probedBindings, _working);
        _working = [];
        (_calls, _probedBindings) = (new(ReferenceEqualityComparer.Instance), []);
        try
        {
            return work();
        }
        finally
        {
            Forget();
            (_calls, _probedBindings, _working) = (calls, bindings, working);
        }
    }

    private void Forget()
    {
        _calls.Clear();
        foreach (var binding in _probedBindings!) _bound.Remove(binding);
    }

    // A value of a type, or of what else is given to the same name; null where that cannot be told.
    private Inferred? Widen(Inferred? held, SExprBase next)
    {
        if (held is null || TypeOf(next) is not { } found) return null;
        // What may be replaced is no longer the map that was written.
        if (held.Literal is not null) held = held with { Literal = null };
        if (found.Type.Equals(Never)) return held;
        var joined = held.Type.Equals(Never) ? SumTypes.Widened(found.Type) : Unify.Join(held.Type, SumTypes.Widened(found.Type));
        if (joined.Equals(TypeExpr.Any)) return null;
        var kept = joined.Equals(held.Type) ? held : held with { Type = joined };
        var nil = found.Type.Equals(TypeExpr.Nil) || found.Type is UnionType union && union.Choices.Contains(TypeExpr.Nil);
        return kept.Lookup && nil && !found.Lookup ? kept with { LookedUp = null } : kept;
    }

    // What an accumulator starts as. One that starts empty holds what is put in it, so its items start as nothing.
    private TypeExpr Starting(SExprBase start, TypeExpr type) =>
        SumTypes.Widened(type) is var widened && StartsEmpty(start) && widened is NamedType { Arguments.Count: > 0 } empty
            ? new NamedType(empty.Name, [.. empty.Arguments.Select(_ => Never)])
            : widened;

    private bool StartsEmpty(SExprBase code) =>
        code is SetValue { Items.Count: 0 } or MapValue { Items.Count: 0 }
        || ItemsWritten(code) is { } items && !items.Any();

    // Nothing was ever put in it, so nothing is known of its items.
    private static TypeExpr Filled(TypeExpr type) => type switch
    {
        NamedType { Arguments.Count: > 0 } named =>
            new NamedType(named.Name, [.. named.Arguments.Select(a => a.Equals(Never) ? TypeExpr.Any : Filled(a))]),
        UnionType union => union.Choices.Select(Filled).Aggregate((a, b) => TypeSubstitution.Union(a, b)),
        _ => type
    };

    // Binds the names of a loop to what they start as and what every recur gives them. A name that is a pattern is null.
    public void BindLoop(List loop, IReadOnlyList<(int At, Symbol Name, SExprBase Start)?> names)
    {
        Inferred?[]? solved = null;
        var solving = false;

        Inferred?[] Solve()
        {
            if (solved is not null) return solved;
            // What is worked out on another loop's assumption is not kept.
            var assumed = _probedBindings is not null;
            var found = new Inferred?[names.Count];
            if (solving) return found;
            solving = true;
            var turns = new List<List>();
            if (loop.Skip(2).All(body => RecursIn(body, turns)) && turns.All(turn => turn.Count == names.Count + 1))
                Assuming(() =>
                {
                    Settle(found, turns);
                    return true;
                });
            solving = false;
            if (!assumed) solved = found;
            else
                // Kept for as long as the assumption, so that each name does not work the loop out again.
                for (var i = 0; i < names.Count; i++)
                    if (names[i] is { } name)
                    {
                        _bound[name.At] = found[i];
                        _probedBindings!.Add(name.At);
                    }
            return found;
        }

        void Settle(Inferred?[] found, List<List> turns)
        {
            var outer = names.Select(n => n is { } name && _bound.TryGetValue(name.At, out var held) ? held : null).ToArray();
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i] is not var (at, name, start)) continue;
                found[i] = TypeOf(start) is { } first
                    ? first with { Type = Starting(start, first.Type), Literal = null, Why = first.Why ?? $"{name.Name} is {Said(start)}" }
                    : null;
                _bound[at] = found[i];
            }

            var changed = true;
            for (var round = 0; changed && round < Rounds; round++)
            {
                changed = false;
                // Each round starts from nothing, as what the last one worked out assumed less.
                Forget();
                foreach (var turn in turns)
                    for (var i = 0; i < names.Count; i++)
                    {
                        if (names[i] is not { } name || found[i] is null) continue;
                        var next = Widen(found[i], turn[i + 1]);
                        if (ReferenceEquals(next, found[i])) continue;
                        found[i] = _bound[name.At] = next;
                        changed = true;
                    }
            }

            if (changed) Array.Clear(found);
            for (var i = 0; i < found.Length; i++)
                if (found[i] is { } settled) found[i] = settled with { Type = Filled(settled.Type) };
            for (var i = 0; i < names.Count; i++)
                if (names[i] is { } name)
                {
                    if (outer[i] is { } held) _bound[name.At] = held;
                    else _bound.Remove(name.At);
                }
        }

        for (var i = 0; i < names.Count; i++)
            if (names[i] is { } name)
            {
                var place = i;
                Bind(name.At, () => Solve()[place]);
            }
    }

    // The recur calls that go round the loop that code is the body of. False where one may be out of sight.
    private bool RecursIn(SExprBase code, List<List> turns)
    {
        switch (code)
        {
            case Symbol { Name: "recur" }:
                return false;
            case VectorValue vector:
                return vector.Items.All(item => RecursIn(item, turns));
            case SetValue set:
                return set.Items.All(item => RecursIn(item, turns));
            case MapValue map:
                return map.Items.All(entry => RecursIn(entry.Key, turns) && RecursIn(entry.Value, turns));
            case List { IsEmpty: false, First: Symbol head } call:
                var word = Evaluator.Unprefixed(head.Name);
                if (word is "quote" or "quasiquote" or "loop" || DefinitionHeads.IsLambda(word) || DefinitionHeads.IsDefn(word))
                    return true;
                if (head.Name == "recur") turns.Add(call);
                else if (source.IsMacro(head)) return false;
                return call.Rest.All(part => RecursIn(part, turns));
            case List list:
                return list.All(part => RecursIn(part, turns));
            default:
                return true;
        }
    }

    // Binds a local to what it starts as and to every value that set! gives it.
    public void BindSetLocal(int at, Symbol name, SExprBase start, IReadOnlyList<SExprBase> written) => Bind(at, () =>
        Assuming(() =>
        {
            if (TypeOf(start) is not { } first) return null;
            var made = first with { Type = SumTypes.Widened(first.Type), Literal = null, Why = first.Why ?? $"{name.Name} is {Said(start)}" };
            var held = Widest(made, before =>
            {
                Inferred? next = before;
                foreach (var value in written)
                {
                    // What a value reads of the local is what it holds so far.
                    _bound[at] = next;
                    _probedBindings!.Add(at);
                    next = Widen(next, value);
                    if (next is null) break;
                }

                return next;
            });
            // A test says nothing of a name that set! writes to, so one that may be nil could not be ruled out.
            return held is not null && TypeSubstitution.WithoutNil(held.Type).Equals(held.Type) && !held.Type.Equals(TypeExpr.Nil)
                ? held
                : null;
        }));

    // Binds an atom or agent to what it is made of and what is written to it. The writes are every way that it changes.
    public void BindCell(int at, Symbol name, SExprBase start, string kind, IReadOnlyList<List> writes) => _cells[at] = () =>
        Assuming(() =>
        {
            if (TypeOf(start) is not { } first) return null;
            var made = first with { Type = SumTypes.Widened(first.Type), Literal = null, Why = $"{name.Name} is {kind} of {Said(start)}" };
            var held = Widest(made, before =>
            {
                Inferred? next = before;
                foreach (var write in writes)
                {
                    // What a write reads of the cell is what it holds so far.
                    _cellTypes[at] = next;
                    switch (((Symbol)write.First).Name)
                    {
                        case "reset!" or "restart-agent" when write.Count == 3:
                            next = Widen(next, write[2]);
                            break;
                        case "compare-and-set!" when write.Count == 4:
                            next = Widen(next, write[3]);
                            break;
                        case "swap!" when write.Count > 2:
                            next = Swapped(next, write);
                            break;
                        // An agent waits for a task that an action returns, and holds what the task gives.
                        case "send" or "send-off" when write.Count > 2:
                            next = Swapped(next, write) is { } sent && !IsTask(sent.Type) ? sent : null;
                            break;
                    }

                    if (next is null) break;
                }

                return next;
            });

            // A cell that only ever holds nil is waiting for something that is written elsewhere.
            return IsNil(held) ? null : held;
        });

    private static bool IsTask(TypeExpr type) => Unify.Show(type).Contains("Task", StringComparison.Ordinal);

    // What a type that starts so comes to where each turn widens it, or null where it does not come to rest.
    private Inferred? Widest(Inferred start, Func<Inferred, Inferred?> turn)
    {
        var held = start;
        for (var round = 0; round < Rounds; round++)
        {
            var next = turn(held);
            Forget();
            if (next is null) return null;
            if (ReferenceEquals(next, held)) return held;
            held = next;
        }

        return null;
    }

    // (swap! cell f args...) writes what (f held args...) gives.
    private Inferred? Swapped(Inferred? held, List write) =>
        held is null ? null : Running(held, write, code => Widen(held, code));

    // What swap! gives, which is what it writes, or else what is known of all that the cell holds.
    private Inferred? Swap(List write)
    {
        var declared = DeclaredHeld(write[1]);
        var held = declared ?? (write[1] is Symbol cell ? CellOf(cell) : null);
        var written = Assuming(() => Running(held, write, TypeOf));
        if (declared is not null)
        {
            if (written is not null && Raises(write, written.Type, declared.Type) is { } raised)
                Report($"{((Symbol)write.First).Name}: {Said(write[1])} holds {Unify.Show(declared.Type)}, but {Said(write[2])} gives {Unify.Show(written.Type)}",
                    PositionOf(write[2], write), $"this gives {Unify.Show(written.Type)}", declared,
                    $"Give a function that gives {Unify.Show(declared.Type)}, or change what {Said(write[1])} is declared to hold.",
                    raised);
            return declared;
        }

        return written is null || written.Type.Equals(TypeExpr.Any) ? held : written;
    }

    // What a cell holds where its declared type says.
    private Inferred? DeclaredHeld(SExprBase cell) =>
        TypeOf(cell) is { } found && HeldBy(found.Type) is { } item ? found with { Type = item } : null;

    // Takes a binding to be of a type for as long as what is being probed lasts.
    private void Assume(int declaration, Inferred? type)
    {
        _bound[declaration] = type;
        _probedBindings!.Add(declaration);
    }

    // What a declared atom or tref holds, or what awaiting a declared task gives; null where that is not said.
    public static TypeExpr? HeldBy(TypeExpr type, params string[] holders) =>
        TypeSubstitution.WithoutNil(type) is NamedType { Arguments: [var item], Name: var name }
        && (holders.Length == 0 ? name is "Atom" or "TRef" : holders.Contains(name))
        && !item.Equals(TypeExpr.Any)
            ? item
            : null;

    // Asks of the code that a swap! runs, with what the cell holds standing in for its first argument; null where
    // that cannot be written.
    private Inferred? Running(Inferred? held, List write, Func<SExprBase, Inferred?> ask)
    {
        // No source can write the space, so where nothing is known it is looked up as nothing.
        var given = new Symbol("held cell");
        var parts = write.ToArray();
        var code = parts[2] switch
        {
            Symbol or KeywordValue => BindingList.Build([parts[2], given, .. parts[3..]], write.Position),
            List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda => lambda.Last(),
            _ => null
        };
        if (code is null) return null;
        if (held is not null)
        {
            _given[given] = held;
            // The parameter of a fn may already be being worked out, as when it is what was asked for.
            if (parts[2] is List written && BindingList.Items(written[1]) is [Symbol first, ..]
                && source.BindingOf(first) is { } at)
            {
                Assume(at, held);
            }
        }
        var found = ask(code);
        _given.Remove(given);
        return found;
    }

    // What reduce has so far: its start, and all that the function gives of that.
    private Inferred? Accumulated(List call, int argument)
    {
        if (call.Count != 4 || argument != 0
            || call[1] is not List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda
            || BindingList.Items(lambda[1]) is not [Symbol so, ..]
            || source.BindingOf(so) is not { } at)
            return null;
        return Assuming(() =>
        {
            if (TypeOf(call[2]) is not { } start) return null;
            var first = start with { Type = Starting(call[2], start.Type), Literal = null, Why = $"{so.Name} starts as {Said(call[2])}" };
            return Widest(first, held =>
            {
                Assume(at, held);
                return Widen(held, lambda.Last());
            }) is { } widest ? widest with { Type = Filled(widest.Type) } : null;
        });
    }

    private Inferred? CellOf(Symbol cell)
    {
        if (source.BindingOf(cell) is not { } at || !_cells.TryGetValue(at, out var work)) return null;
        if (_cellTypes.TryGetValue(at, out var known)) return known;
        _cellTypes[at] = null;
        var found = work();
        if (_probedBindings is null) _cellTypes[at] = found;
        else _cellTypes.Remove(at);
        return found;
    }

    // A parameter of a function that is given to another to call.
    internal sealed record TakenParameter(string Called, string Name, TypeExpr Type, bool IsRest, bool IsRequired);

    // The parameters that a function takes by place, each Any where it says no type; none where it is not known.
    public IReadOnlyList<TakenParameter> TakenBy(SExprBase function) => function switch
    {
        List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda when BindingList.Items(lambda[1]) is { } written =>
        [
            .. Evaluator.ByPlace(written).Select(p => p is List annotated && TypeSyntax.IsAnnotated(annotated)
                ? new TakenParameter("the fn", annotated.First.ToSyntax(),
                    source.ReadType(TypeSyntax.Split(annotated).Type, []) ?? TypeExpr.Any, false, true)
                : new TakenParameter("the fn", p.ToSyntax(), TypeExpr.Any, false, true))
        ],
        Symbol head => source.CalleeOf(head) switch
        {
            Callable.Program { Closure: var closure } =>
            [
                .. closure.Parameters.Take(closure.Parameters.Length - closure.KeyCount).Select((name, i) =>
                    new TakenParameter(head.Name, name, closure.Types?.Each[i]?.Type ?? TypeExpr.Any,
                        closure.IsVariadic && i == closure.Required + closure.OptionalCount, i < closure.Required))
            ],
            Callable.Library { Signature: var signature } =>
            [
                .. signature.Parameters.Where(p => p.Kind != ParameterKind.Key).Select(p => new TakenParameter(head.Name, p.Name,
                    p.Type ?? TypeExpr.Any, p.Kind == ParameterKind.Rest, p.Kind == ParameterKind.Positional))
            ],
            _ => []
        },
        _ => []
    };

    // The parameter that the argument at a place is for.
    internal static TakenParameter? ParameterAt(IReadOnlyList<TakenParameter> parameters, int at) =>
        at < parameters.Count && !parameters[at].IsRest ? parameters[at] : parameters.FirstOrDefault(p => p.IsRest);

    // The parameters that the items of what apply spreads may reach, after as many arguments by place.
    public static IEnumerable<TakenParameter> Spreading(IReadOnlyList<TakenParameter> parameters, int placed) =>
        parameters.Where((p, i) => p.IsRest || p.IsRequired && i >= placed);

    // The arguments that apply gives by place, and then the items of the last where it is written out.
    public (IReadOnlyList<SExprBase> Placed, SExprBase? Spread) Spread(SExprBase[] arguments) =>
        ItemsWritten(arguments[^1]) is { } written
            ? ([.. arguments[..^1], .. written], null)
            : (arguments[..^1], arguments[^1]);

    // What apply gives a function is judged as the arguments of a call of it are.
    private void JudgeApplied(SExprBase function, SExprBase[] arguments)
    {
        if (function is not Symbol name || source.CalleeOf(name) is not Callable.Program) return;
        var parameters = TakenBy(function);
        var (placed, spread) = Spread(arguments);
        for (var i = 0; i < placed.Count; i++)
            if (ParameterAt(parameters, i) is { } taken && TypeOf(placed[i]) is { } given)
                ReportGiven("apply", name.Name, placed[i], taken.Type, given.Type, given, placed[i].Position, false);
        if (spread is null || TypeOf(spread) is not { } whole || ItemsOf(whole.Type, "Seq") is not { } item) return;
        foreach (var taken in Spreading(parameters, placed.Count))
            if (!ReportGiven("apply", name.Name, spread, taken.Type, item, whole, spread.Position, true)) break;
    }

    // (apply f x... more) gives what f does.
    private Inferred? Applied(SExprBase function, SExprBase[] arguments)
    {
        JudgeApplied(function, arguments);
        TypeExpr? result = null;
        switch (function)
        {
            case List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda:
                return TypeOf(lambda.Last());
            case Symbol head when source.CalleeOf(head) is Callable.Program { Closure: var closure }:
                if (closure.IsAsync || closure.TypeVariables.Count > 0 || closure.Returns is { Type.Spelling.Match: not null }) return null;
                if (closure.Returns is null) return source.ResultOf(head);
                result = closure.Returns.Type;
                break;
            case Symbol head when source.CalleeOf(head) is Callable.Library { Signature: var signature }:
                if (head.Name is "+" or "-" or "*" && ItemsOfAll(arguments) is { } number) return number;
                result = signature.Result;
                break;
            case Symbol head:
                return source.ResultOf(head);
        }

        return result is null || result.Equals(TypeExpr.Any) || Unify.HasVariables(result)
            ? null
            : new(result, $"{Said(function)} gives {Unify.Show(result)}");
    }

    // The one kind of number that all that is applied to is, or null.
    private Inferred? ItemsOfAll(SExprBase[] arguments)
    {
        var types = arguments.Select((argument, i) => Unbounded(
            TypeOf(argument) is not { } found ? null
            : i < arguments.Length - 1 ? found.Type
            : ItemsOf(found.Type, "Seq"))).Distinct().ToList();
        return types is [NamedType { Name: "Integer" or "Decimal" or "Double" } one] ? new(one) : null;
    }

    // (nth coll index not-found), with the index written first or second.
    private Inferred? Nth(SExprBase[] arguments)
    {
        var (coll, index) = (arguments[0], arguments[1]);
        if (TypeOf(coll) is { Type: NamedType { Name: "Integer" } }) (coll, index) = (index, coll);
        if (TypeOf(coll) is not { } whole) return null;
        var item = NotNil(whole.Type) is TupleType
            ? index is IntValue { Value: >= 0 and <= int.MaxValue } literal ? ItemOf(whole, (int)literal.Value) : null
            : ItemOf(whole);
        if (item is null) return null;
        return OrMissing(item, arguments.Length == 3 ? arguments[2] : null, "nth");
    }

    // The item, or what is given instead where there is none: nil where nothing is written.
    private Inferred? OrMissing(Inferred item, SExprBase? instead, string verb)
    {
        // An empty collection has no item of another type than the ones found.
        var missing = instead is null ? TypeExpr.Nil : IsEmptyOf(instead, item.Type) ? item.Type : TypeOf(instead)?.Type;
        if (missing is null) return null;
        var joined = Unify.Join(item.Type, missing);
        return joined.Equals(TypeExpr.Any) ? null : item with { Type = joined, Why = $"{verb} gives {Unify.Show(joined)}" };
    }

    private bool IsEmptyOf(SExprBase code, TypeExpr type) => type is NamedType { Name: var name } && code switch
    {
        VectorValue { Items.Length: 0 } => name is "Vector",
        _ => name is "List" && Called(code, "list") is { Length: 1 }
    };

    // What is left of a sequence after the items that a pattern names, which is nil where none are.
    private static Inferred? RestOf(Inferred whole) =>
        ItemsOf(whole.Type, "Seq") is { } item
            ? whole with { Type = TypeSubstitution.Union(new NamedType("Seq", item), TypeExpr.Nil) }
            : null;

    private void BindMapPattern(MapValue map, Func<Inferred?> given, Action<Symbol, Func<Inferred?>> bind,
        bool matching)
    {
        var defaults = map.Items.TryGetValue(new KeywordValue("or"), out var or) && or is MapValue written ? written : MapValue.Empty;
        foreach (var (key, value) in map.Items)
            switch (key)
            {
                case KeywordValue { Name: "as" }:
                    BindPattern(value, given, bind, matching);
                    break;
                case KeywordValue { Name: "keys" or "strs" } kind when value is VectorValue names:
                    foreach (var name in names.Items.OfType<Symbol>())
                        Take(name, kind.Name == "keys" ? new KeywordValue(name.Name) : new StringValue(name.Name));
                    break;
                case KeywordValue:
                    break;
                default:
                    Take(key, value);
                    break;
            }

        void Take(SExprBase name, SExprBase under) => BindPattern(name, () =>
        {
            var fallback = name is Symbol && defaults.Items.TryGetValue(name, out var chosen) ? chosen : null;
            if (given() is not { } whole) return null;
            if (whole.Written is { } written && LiteralName(under) is not null)
            {
                if (written.Items.ContainsKey(under)) return Entry(whole, under);
                if (Lacks(written, under)) return Absent(written, under, fallback);
            }

            if (Under(whole, under, mayBeMissing: fallback is null) is not { } found) return null;
            if (fallback is null) return found;
            if (TypeOf(fallback) is not { } other) return null;
            var joined = Unify.Join(found.Type, other.Type);
            return joined.Equals(TypeExpr.Any) ? null : found with { Type = joined };
        }, bind, matching);
    }

    // What a map, or a record, holds under a key, with nil where the key may be missing and nothing stands in for it.
    private Inferred? Under(Inferred whole, SExprBase key, bool mayBeMissing)
    {
        var type = TypeSubstitution.WithoutNil(whole.Type);
        TypeExpr? held = null;
        if (type is NamedType { Name: "Map", Arguments: [var keys, var values] })
        {
            var wanted = key is KeywordValue ? "Keyword" : key is StringValue ? "String" : null;
            if (wanted is not null && !Relations.Refuses(new NamedType(wanted), keys) && !values.Equals(TypeExpr.Any))
                held = mayBeMissing ? TypeSubstitution.Union(values, TypeExpr.Nil) : values;
        }
        else if (key is KeywordValue keyword)
        {
            if (Intersection.ShapeIn(type) is { } shape)
            {
                if (shape.Entries.FirstOrDefault(e => e.Key == keyword.Name) is { } entry)
                    held = entry.Optional && mayBeMissing ? TypeSubstitution.Union(entry.Type, TypeExpr.Nil) : entry.Type;
            }
            else if (CaseOf(type) is { } made && made.Fields.FirstOrDefault(f => f.Name == keyword.Name) is { Type: { } field })
                held = field;
        }

        return held is null || held.Equals(TypeExpr.Any)
            ? null
            : new(held, $"{key.ToSyntax()} holds {Unify.Show(held)}", whole.At)
                
                {
                    OwnChoices = whole.OwnChoices || CaseOf(type) is not null,
                    Branched = whole.Branched && CaseOf(type) is null
                };
    }
}
