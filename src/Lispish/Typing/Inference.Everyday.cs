namespace Lispish;

// The types of what is written every day and declared nowhere: names that go round a loop or live in an atom, what a
// pattern takes apart, and what apply and nth give.
internal sealed partial class Inference
{
    private const int Rounds = 4;

    // What is taken to be the type of code while a loop or an atom is worked out.
    private readonly Dictionary<SExprBase, Inferred> _given = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<int, Func<Inferred?>> _cells = [];

    // What has been worked out on an assumption, which is forgotten with it.
    private List<List>? _probedCalls;

    private List<int>? _probedBindings;

    private void Report(string message, SourcePosition at, string label, Inferred origin, string hint)
    {
        if (_probedCalls is null) source.Report(message, at, label, origin, hint);
    }

    private void ReportStrict(string message, SourcePosition at, string label, Inferred origin, string hint)
    {
        if (_probedCalls is null) source.ReportStrict(message, at, label, origin, hint);
    }

    private void UnknownColumn(string message, SourcePosition at, string label, string hint, string name,
        IReadOnlyList<string> near, Inferred origin)
    {
        if (_probedCalls is null) source.UnknownColumn(message, at, label, hint, name, near, origin);
    }

    private T Assuming<T>(Func<T> work)
    {
        var (calls, bindings) = (_probedCalls, _probedBindings);
        (_probedCalls, _probedBindings) = ([], []);
        try
        {
            return work();
        }
        finally
        {
            foreach (var call in _probedCalls) _calls.Remove(call);
            foreach (var binding in _probedBindings) _bound.Remove(binding);
            (_probedCalls, _probedBindings) = (calls, bindings);
        }
    }

    // A value of a type, or of what else is given to the same name; null where that cannot be told.
    private Inferred? Widen(Inferred? held, SExprBase next)
    {
        if (held is null || TypeOf(next) is not { } found) return null;
        if (found.Type.Equals(Never)) return held;
        var joined = held.Type.Equals(Never) ? SumTypes.Widened(found.Type) : Unify.Join(held.Type, SumTypes.Widened(found.Type));
        return joined.Equals(TypeExpr.Any) ? null : joined.Equals(held.Type) ? held : held with { Type = joined };
    }

    // Binds the names of a loop to what they start as and what every recur gives them. A name that is a pattern is null.
    public void BindLoop(List loop, IReadOnlyList<(int At, Symbol Name, SExprBase Start)?> names)
    {
        Inferred?[]? solved = null;
        var solving = false;

        Inferred?[] Solve()
        {
            if (solved is not null) return solved;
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
            return solved = found;
        }

        void Settle(Inferred?[] found, List<List> turns)
        {
            var outer = names.Select(n => n is { } name && _bound.TryGetValue(name.At, out var held) ? held : null).ToArray();
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i] is not var (at, name, start)) continue;
                found[i] = TypeOf(start) is { } first
                    ? first with { Type = SumTypes.Widened(first.Type), Why = first.Why ?? $"{name.Name} is {Said(start)}" }
                    : null;
                _bound[at] = found[i];
            }

            var changed = true;
            for (var round = 0; changed && round < Rounds; round++)
            {
                changed = false;
                // Each round starts from nothing, as what the last one worked out assumed less.
                foreach (var call in _probedCalls!) _calls.Remove(call);
                foreach (var binding in _probedBindings!) _bound.Remove(binding);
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

    // Binds an atom to what it is made of and what is written to it. The writes are every way that it changes.
    public void BindCell(int at, Symbol name, SExprBase start, IReadOnlyList<List> writes) => _cells[at] = () =>
        Assuming(() =>
        {
            if (TypeOf(start) is not { } first) return null;
            Inferred? held = first with { Type = SumTypes.Widened(first.Type), Why = $"{name.Name} is an atom of {Said(start)}" };
            var changed = true;
            for (var round = 0; changed && held is not null && round < Rounds; round++)
            {
                var before = held;
                foreach (var write in writes)
                {
                    switch (((Symbol)write.First).Name)
                    {
                        case "reset!" when write.Count == 3:
                            held = Widen(held, write[2]);
                            break;
                        case "compare-and-set!" when write.Count == 4:
                            held = Widen(held, write[3]);
                            break;
                        case "swap!" when write.Count > 2:
                            held = Swapped(held, write);
                            break;
                    }

                    if (held is null) break;
                }

                changed = !ReferenceEquals(before, held);
                foreach (var call in _probedCalls!) _calls.Remove(call);
                foreach (var binding in _probedBindings!) _bound.Remove(binding);
            }

            return changed ? null : held;
        });

    // (swap! cell f args...) writes what (f held args...) gives.
    private Inferred? Swapped(Inferred? held, List write)
    {
        if (held is null) return null;
        var given = new Symbol("held");
        var parts = write.ToArray();
        var applied = parts[2] switch
        {
            Symbol function => BindingList.Build([function, given, .. parts[3..]], write.Position),
            List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda => lambda.Last(),
            _ => null
        };
        if (applied is null) return null;
        _given[given] = held;
        var next = Widen(held, applied);
        _given.Remove(given);
        return next;
    }

    private readonly Dictionary<int, Inferred?> _cellTypes = [];

    private Inferred? CellOf(Symbol cell)
    {
        if (source.BindingOf(cell) is not { } at || !_cells.TryGetValue(at, out var work)) return null;
        if (_cellTypes.TryGetValue(at, out var known)) return known;
        _cellTypes[at] = null;
        var found = work();
        if (_probedCalls is null) _cellTypes[at] = found;
        else _cellTypes.Remove(at);
        return found;
    }

    // (apply f x... more) gives what f does.
    private Inferred? Applied(SExprBase function, SExprBase[] arguments)
    {
        TypeExpr? result = null;
        switch (function)
        {
            case List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda:
                return TypeOf(lambda.Last());
            case Symbol head when source.CalleeOf(head) is Callable.Program { Closure: var closure }:
                if (closure.IsAsync || closure.TypeVariables.Count > 0 || closure.Returns is { Type.Match: not null }) return null;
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
        var types = arguments.Select((argument, i) =>
            TypeOf(argument) is not { } found ? null
            : i < arguments.Length - 1 ? found.Type
            : ItemsOf(found.Type, "Seq")).Distinct().ToList();
        return types is [NamedType { Name: "Integer" or "Decimal" or "Double" } one] ? new(one) : null;
    }

    // (nth coll index not-found), with the index written first or second.
    private Inferred? Nth(SExprBase[] arguments)
    {
        var (coll, index) = (arguments[0], arguments[1]);
        if (TypeOf(coll) is { Type: NamedType { Name: "Integer" } }) (coll, index) = (index, coll);
        if (TypeOf(coll) is not { } whole) return null;
        var item = NotNil(whole.Type) is TupleType
            ? index is IntValue literal ? ItemOf(whole, (int)literal.Value) : null
            : ItemOf(whole);
        if (item is null) return null;
        var missing = arguments.Length == 3 ? TypeOf(arguments[2])?.Type : TypeExpr.Nil;
        if (missing is null) return null;
        var joined = Unify.Join(item.Type, missing);
        return joined.Equals(TypeExpr.Any) ? null : item with { Type = joined, Why = $"nth gives {Unify.Show(joined)}" };
    }

    // What is left of a sequence after the items that a pattern names, which is nil where none are.
    private static Inferred? RestOf(Inferred whole) =>
        ItemsOf(whole.Type, "Seq") is { } item
            ? whole with { Type = TypeSubstitution.Union(new NamedType("Seq", item), TypeExpr.Nil) }
            : null;

    private void BindMapPattern(MapValue map, Func<Inferred?> given, Action<Symbol, Func<Inferred?>> bind)
    {
        var defaults = map.Items.TryGetValue(new KeywordValue("or"), out var or) && or is MapValue written ? written : MapValue.Empty;
        foreach (var (key, value) in map.Items)
            switch (key)
            {
                case KeywordValue { Name: "as" }:
                    BindPattern(value, given, bind);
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
            if (given() is not { } whole || Under(whole, under) is not { } found) return null;
            if (name is not Symbol || !defaults.Items.TryGetValue(name, out var fallback)) return found;
            if (TypeOf(fallback) is not { } other) return null;
            var joined = Unify.Join(found.Type, other.Type);
            return joined.Equals(TypeExpr.Any) ? null : found with { Type = joined };
        }, bind);
    }

    // What a map, or a record, holds under a key.
    private Inferred? Under(Inferred whole, SExprBase key)
    {
        var type = TypeSubstitution.WithoutNil(whole.Type);
        TypeExpr? held = null;
        if (type is NamedType { Name: "Map", Arguments: [var keys, var values] })
        {
            var wanted = key is KeywordValue ? "Keyword" : key is StringValue ? "String" : null;
            if (wanted is not null && !Unify.Never(new NamedType(wanted), keys) && !values.Equals(TypeExpr.Any))
                held = TypeSubstitution.Union(values, TypeExpr.Nil);
        }
        else if (key is KeywordValue keyword)
        {
            if (Intersection.ShapeIn(type) is { } shape)
            {
                if (shape.Entries.FirstOrDefault(e => e.Key == keyword.Name) is { } entry)
                    held = entry.Optional ? TypeSubstitution.Union(entry.Type, TypeExpr.Nil) : entry.Type;
            }
            else if (CaseOf(type) is { } made && made.Fields.FirstOrDefault(f => f.Name == keyword.Name) is { Type: { } field })
                held = field;
        }

        return held is null || held.Equals(TypeExpr.Any)
            ? null
            : new(held, $"{key.ToSyntax()} holds {Unify.Show(held)}", whole.At);
    }
}
