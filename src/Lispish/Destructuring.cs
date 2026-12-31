using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lispish;

/// <summary>
/// Rewrites the patterns that are written where a name is bound into plain names and values, so that only plain names
/// are ever bound. The value being taken apart is held under the pattern's own text, which no program can write as a name.
/// </summary>
internal static class Destructuring
{
    private static readonly ConditionalWeakTable<List, List> Expanded = [];

    public static bool IsPattern(SExprBase code) => code is VectorValue or MapValue;

    /// <summary>The names and values of a let, with each pattern written out. The same list if there is none.</summary>
    public static List Bindings(List bindings)
    {
        if (!HasPattern(bindings)) return bindings;
        return Expanded.GetValue(bindings, static written =>
        {
            var flat = new System.Collections.Generic.List<SExprBase>();
            for (var rest = written; !rest.IsEmpty; rest = rest.Rest.Rest)
            {
                if (rest.Rest.IsEmpty)
                {
                    flat.Add(rest.First);
                    break;
                }

                Bind(rest.First, rest.Rest.First, flat);
            }

            return BindingList.Build(CollectionsMarshal.AsSpan(flat), written.Position);
        });
    }

    // Walked by hand, as this runs every time a let does.
    private static bool HasPattern(List bindings)
    {
        for (var rest = bindings; !rest.IsEmpty; rest = rest.Rest.IsEmpty ? rest.Rest : rest.Rest.Rest)
            if (IsPattern(rest.First)) return true;
        return false;
    }

    /// <summary>Every name that a pattern binds. A part that is not one is passed over.</summary>
    public static IEnumerable<Symbol> Names(SExprBase pattern) => pattern switch
    {
        Symbol { Package: null, Name: not "&" } name => [name],
        VectorValue vector => vector.Items.SelectMany(Names),
        MapValue map => map.Items.SelectMany(entry => entry.Key is KeywordValue { Name: "keys" or "strs" or "as" }
            ? Names(entry.Value)
            : Names(entry.Key)),
        _ => []
    };

    /// <summary>The expressions that a pattern gives for the names that have no value.</summary>
    public static IEnumerable<SExprBase> Defaults(SExprBase pattern) => pattern switch
    {
        VectorValue vector => vector.Items.SelectMany(Defaults),
        MapValue map => map.Items.SelectMany(entry => entry is { Key: KeywordValue { Name: "or" }, Value: MapValue or }
            ? or.Items.Values
            : Defaults(entry.Key)),
        _ => []
    };

    private static void Bind(SExprBase pattern, SExprBase value, System.Collections.Generic.List<SExprBase> into)
    {
        switch (pattern)
        {
            case VectorValue vector:
                BindSequence(vector, value, into);
                break;
            case MapValue map:
                BindMap(map, value, into);
                break;
            case Symbol { Package: null }:
                into.Add(pattern);
                into.Add(value);
                break;
            default:
                throw Unbindable(pattern);
        }
    }

    private static void BindSequence(VectorValue pattern, SExprBase value, System.Collections.Generic.List<SExprBase> into)
    {
        var whole = Hold(pattern, Call(pattern.Position, "%pattern-sequence", value), into);
        var items = pattern.Items;
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i] is KeywordValue { Name: "as" })
            {
                Bind(NameAfterAs(pattern, i), whole, into);
                i++;
            }
            else if (items[i] is Symbol { Package: null, Name: "&" })
            {
                var after = items.Length - i - 1;
                if (after != 1 && !(after == 3 && items[i + 2] is KeywordValue { Name: "as" }))
                    throw Wrong("& takes the one pattern that follows it, and then only :as", items[i].Position,
                        "one pattern goes after this", "Write the rest pattern, as in [a & more] or [a & more :as all].");
                var rest = Call(pattern.Position, "%pattern-rest", whole, new IntValue(i));
                Bind(items[i + 1], items[i + 1] is MapValue ? Call(pattern.Position, "%pattern-options", rest) : rest, into);
                i++;
            }
            else
            {
                Bind(items[i], Call(pattern.Position, "%pattern-item", whole, new IntValue(i)), into);
            }
        }
    }

    private static SExprBase NameAfterAs(VectorValue pattern, int at) =>
        at + 1 < pattern.Items.Length && pattern.Items[at + 1] is Symbol { Package: null } name
            ? name
            : throw Wrong(":as takes a name after it", At(pattern.Items[at], pattern),
                "no name follows this", "Write a name for the whole value, as in [a b :as all].");

    private static void BindMap(MapValue pattern, SExprBase value, System.Collections.Generic.List<SExprBase> into)
    {
        var whole = Hold(pattern, Call(pattern.Position, "%pattern-map", value), into);
        var defaults = MapValue.Empty;
        if (pattern.Items.TryGetValue(new KeywordValue("or"), out var or))
            defaults = or as MapValue ?? throw Wrong(":or takes a map from names to values", At(or, pattern),
                "this is not a map", "Give each default by the name, as in {:keys [a] :or {a 1}}.");

        // A map has no order of its own, so the names are bound in the order they were written.
        foreach (var (key, written) in pattern.Items.OrderBy(e => Order(e.Key)).ThenBy(e => Order(e.Value)))
        {
            switch (key)
            {
                case KeywordValue { Name: "as" }:
                    if (written is not Symbol { Package: null })
                        throw Wrong(":as takes a name after it", At(written, pattern),
                            "this is not a name", "Write a name for the whole map, as in {:keys [a] :as m}.");
                    Bind(written, whole, into);
                    break;
                case KeywordValue { Name: "keys" or "strs" } kind:
                    var names = written as VectorValue
                        ?? throw Wrong($":{kind.Name} takes a vector of names", At(written, pattern),
                            "this is not a vector", $"Put the names in square brackets, as in {{:{kind.Name} [a b]}}.");
                    foreach (var item in names.Items)
                    {
                        if (item is not Symbol { Package: null } name)
                            throw Wrong($":{kind.Name} takes a vector of names, got {item.ToSyntax()}", At(item, pattern),
                                "this is not a name", $"Write the name without a colon or quotes, as in {{:{kind.Name} [a b]}}.");
                        SExprBase from = kind.Name == "keys" ? new KeywordValue(name.Name) : new StringValue(name.Name);
                        Get(name, from);
                    }

                    break;
                case KeywordValue { Name: "or" }:
                    break;
                case KeywordValue other:
                    throw Wrong($"A map pattern has no :{other.Name}; it takes :keys, :strs, :as and :or", At(other, pattern),
                        $"a map pattern has no :{other.Name}",
                        Suggest.DidYouMean(Suggest.Similar(":" + other.Name, [":keys", ":strs", ":as", ":or"]))
                        ?? "To name the value under a key, write the name first, as in {n :name}.");
                default:
                    Get(key, written);
                    break;
            }
        }

        void Get(SExprBase name, SExprBase from)
        {
            Bind(name, name is Symbol && defaults.Items.TryGetValue(name, out var fallback)
                ? Call(pattern.Position, "%pattern-get", whole, from, fallback)
                : Call(pattern.Position, "%pattern-need", whole, from), into);
        }
    }

    private static (int, int) Order(SExprBase code) => (code.Position.Line, code.Position.Column);

    private static SourcePosition At(SExprBase code, SExprBase pattern) =>
        code.Position.IsKnown ? code.Position : pattern.Position;

    private static Symbol Hold(SExprBase pattern, SExprBase value, System.Collections.Generic.List<SExprBase> into)
    {
        var whole = new Symbol(pattern.ToSyntax()) { Position = pattern.Position };
        into.Add(whole);
        into.Add(value);
        return whole;
    }

    private static List Call(SourcePosition at, string function, params SExprBase[] arguments) =>
        BindingList.Build([new Symbol(function), .. arguments], at);

    public static EvalException Unbindable(SExprBase code) => Wrong(
        $"expected a name or a pattern to bind, got {code.ToSyntax()}", code.Position,
        "this cannot be bound", "Write a name, a vector pattern such as [a b], or a map pattern such as {:keys [a b]}.");

    public static EvalException BoundTwice(Symbol name) => Wrong(
        $"{name.Name} is bound twice in the parameters", name.Position,
        $"{name.Name} is already bound", "Give one of them another name.");

    private static EvalException Wrong(string message, SourcePosition at, string label, string hint) =>
        new(message, at)
        {
            Explain = _ => new Diagnostic("Wrong pattern") { Primary = new Label(default, label), Hint = hint }
        };
}
