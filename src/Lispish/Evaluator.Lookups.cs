namespace Lispish;

// Keywords and the immutable maps, sets and vectors are called to look something up.
public sealed partial class Evaluator
{
    internal static bool IsLookup(SExprBase value) => value is KeywordValue or MapValue or SetValue or VectorValue;

    /// <summary>Whether a value can be called, as a function or as a lookup.</summary>
    internal static bool IsCallable(SExprBase value) => IsFunction(value) || IsLookup(value);

    // A lookup is called as a built-in, so that a wrong number of arguments is explained from a signature.
    private BuiltinFunction LookupOf(SExprBase value) => value switch
    {
        KeywordValue keyword => new(keyword.ToSyntax(), (args, at) => args.Count is 1 or 2
            ? Entry(keyword, args[0], args.Count == 2 ? args[1] : NilValue.Instance, at)
            : throw EvalException.Misused($"{keyword.ToSyntax()} takes a map, then an optional default"))
        {
            Signature = "map &optional default"
        },
        MapValue map => new("{...}", (args, _) => args.Count is 1 or 2
            ? map.Items.TryGetValue(args[0], out var found) ? found : args.Count == 2 ? args[1] : NilValue.Instance
            : throw EvalException.Misused("A map takes a key, then an optional default"))
        {
            Signature = "key &optional default"
        },
        SetValue set => new("#{...}", (args, _) => args.Count == 1
            ? set.Items.Contains(args[0]) ? args[0] : NilValue.Instance
            : throw EvalException.Misused("A set takes one item"))
        {
            Signature = "item"
        },
        _ => new("#(...)", (args, _) => args.Count == 1
            ? ItemAt((VectorValue)value, args[0])
            : throw EvalException.Misused("A vector takes one index"))
        {
            Signature = "index"
        }
    };

    // What (get collection key default) gives, except that nil has no entries.
    private SExprBase Entry(KeywordValue key, SExprBase collection, SExprBase fallback, SourcePosition at)
    {
        switch (collection)
        {
            case MapValue map:
                return map.Items.TryGetValue(key, out var found) ? found : fallback;
            case NilValue:
                return fallback;
            case DotNetObject { Value: { } inner } when IsDictionary(inner):
                _core.TryLookup("get", out var get);
                return Invoke(get, [collection, key, fallback], at);
            default:
                var name = key.ToSyntax();
                var hint = collection is ISequence && Sequences.IsSequence(collection)
                    ? $"To get {name} from each item, use map, as in (map {name} items)."
                    : $"{name} looks itself up in a map, as in ({name} {{{name} 1}}).";
                throw EvalException.Blaming($"{name}: expected a map, got {collection.ToSyntax()}",
                    new Blame(0, name, "hash-map", collection)
                    {
                        Hint = hint,
                        LabelsCall = true
                    });
        }
    }

    private static bool IsDictionary(object value) =>
        value is System.Collections.IDictionary
        || value.GetType().GetMethods().Any(m => m.Name == "ContainsKey")
        || value.GetType().GetInterfaces().Any(i => i.IsGenericType
            && (i.GetGenericTypeDefinition() == typeof(IDictionary<,>)
                || i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));

    private static SExprBase ItemAt(VectorValue vector, SExprBase index)
    {
        if (index is not (ByteValue or IntValue or BigIntValue))
            throw EvalException.Blaming($"A vector's index is an Integer, got {index.ToSyntax()}",
                new Blame(0, "a vector", "Integer", index)
                {
                    Fault = ("Type mismatch", $"this is {Blame.Describe(index)}, not an index"),
                    Hint = "A vector is read by index, counting from 0, as in (#(10 20) 1).",
                    LabelsCall = true
                });

        var at = WholeNumber(index, "vector");
        if (at >= 0 && at < vector.Count && index is not BigIntValue { Value.Sign: < 0 }) return vector[(int)at];

        var items = vector.Count == 1 ? "1 item" : $"{vector.Count} items";
        throw EvalException.Blaming($"Index {index.ToSyntax()} is out of range for a vector of {items}",
            new Blame(0, "a vector", "Integer", index)
            {
                Fault = ("Index out of range", $"the vector has {items}"),
                Hint = vector.Count switch
                {
                    0 => "An empty vector has no items to give.",
                    1 => "The only index is 0.",
                    _ => $"Use an index from 0 to {vector.Count - 1}."
                },
                LabelsCall = true
            });
    }
}
