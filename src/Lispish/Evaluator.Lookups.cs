using System.Numerics;
using System.Runtime.ExceptionServices;

namespace Lispish;

// Keywords and the immutable maps, sets and vectors are called to look something up.
public sealed partial class Evaluator
{
    private SExprBase? _get;

    internal static bool IsLookup(SExprBase value) => value is KeywordValue or MapValue or SetValue or VectorValue;

    /// <summary>Whether a value can be called, as a function or as a lookup.</summary>
    internal static bool IsCallable(SExprBase value) => DotNet.IsFunction(value) || IsLookup(value);

    internal static (int Required, int Most) LookupArity(SExprBase lookup) =>
        (1, lookup is KeywordValue or MapValue ? 2 : 1);

    // Not wrapped in a BuiltinFunction, so that a lookup allocates nothing.
    private SExprBase CallLookup(SExprBase lookup, SExprBase[] args, SourcePosition at, List? call)
    {
        var (required, most) = LookupArity(lookup);
        if (args.Length < required || args.Length > most) throw WrongLookupArity(lookup, call, at);

        var fallback = args.Length == 2 ? args[1] : NilValue.Instance;
        return lookup switch
        {
            KeywordValue keyword => Entry(keyword, args[0], fallback, args.Length == 2, call, at),
            MapValue map => TryLookUp(map, args[0], out var found) ? found : fallback,
            SetValue set => Holds(set, args[0]) ? args[0] : NilValue.Instance,
            _ => ItemAt((VectorValue)lookup, args[0], call, at)
        };
    }

    private static (string Name, CallSignature Signature, string Misuse) Describe(SExprBase lookup) => lookup switch
    {
        KeywordValue keyword => (keyword.ToSyntax(), new(keyword.ToSyntax(), ["map", "&optional", "default"]),
            $"{keyword.ToSyntax()} takes a map, then an optional default"),
        MapValue => ("{...}", new("{...}", ["key", "&optional", "default"]), "A map takes a key, then an optional default"),
        SetValue => ("#{...}", new("#{...}", ["item"]), "A set takes one item"),
        _ => ("[...]", new("[...]", ["index"]), "A vector takes one index")
    };

    private static EvalException WrongLookupArity(SExprBase lookup, List? call, SourcePosition at)
    {
        var (name, signature, misuse) = Describe(lookup);
        var error = EvalException.Misused(misuse);
        if (!at.IsKnown) return error;

        var diagnostic = ExplainShape(call, at, name, signature);
        if (call is { Count: 1, First: VectorValue or MapValue or SetValue })
            diagnostic = AdviseValueAlone(diagnostic, call.First.ToSyntax(), call.First.Position);
        return error.Placed(at, diagnostic);
    }

    // An enum's value also finds the keyword that it is written as, so that a lookup is the same before and after a
    // keyword is made that value.
    private static bool TryLookUp(MapValue map, SExprBase key, out SExprBase value) =>
        map.Items.TryGetValue(key, out value!) || WrittenAs(key) is { } keyword && map.Items.TryGetValue(keyword, out value!);

    private static bool Holds(SetValue set, SExprBase item) =>
        set.Items.Contains(item) || WrittenAs(item) is { } keyword && set.Items.Contains(keyword);

    // The key that a change is made to: the keyword that an enum's value finds, where that is what is held.
    private static SExprBase HeldAs(SExprBase key, Func<SExprBase, bool> holds) =>
        WrittenAs(key) is { } keyword && !holds(key) && holds(keyword) ? keyword : key;

    // The arguments of a change to a map or set, with each key after the first argument as it is held.
    private static IReadOnlyList<SExprBase> WithHeldKeys(
        IReadOnlyList<SExprBase> args, int step, Func<SExprBase, bool> holds)
    {
        SExprBase[]? changed = null;
        for (var i = 1; i < args.Count; i += step)
        {
            var key = HeldAs(args[i], holds);
            if (ReferenceEquals(key, args[i])) continue;
            changed ??= [.. args];
            changed[i] = key;
        }

        return changed ?? args;
    }

    private static KeywordValue? WrittenAs(SExprBase key) =>
        key is DotNetObject { Value: System.Enum value } && DotNet.EnumSyntax(value) is [':', .. var name]
            ? new KeywordValue(name)
            : null;

    // What (get collection key default) gives, except that nil has no entries.
    private SExprBase Entry(
        KeywordValue key, SExprBase collection, SExprBase fallback, bool hasDefault, List? call, SourcePosition at) =>
        collection switch
        {
            RecordValue record => record.Type.Fields.IndexOf(key.Name) is >= 0 and var field ? record.Values[field]
                : hasDefault ? fallback
                : throw PlaceIn(UnknownField(key.ToSyntax(), key, record.Type, 0), call, at),
            MapValue map => map.Items.TryGetValue(key, out var found) ? found : fallback,
            NilValue => fallback,
            DotNetObject => DotNetEntry(key, collection, fallback, call, at),
            _ => throw PlaceIn(NotAMap(key, collection), call, at)
        };

    // get decides what can be read, so what it refuses is only classified once it has refused it.
    private SExprBase DotNetEntry(
        KeywordValue key, SExprBase collection, SExprBase fallback, List? call, SourcePosition at)
    {
        _get ??= CoreValue("get");
        ExceptionDispatchInfo refused;
        try
        {
            return Invoke(_get, [collection, key, fallback], at);
        }
        catch (EvalException e)
        {
            refused = ExceptionDispatchInfo.Capture(e);
        }

        if (IsTruthy(Invoke(CoreValue("%dictionary?"), [collection], default))) refused.Throw();
        throw PlaceIn(NotAMap(key, collection), call, at);
    }

    private SExprBase CoreValue(string name)
    {
        _core.TryLookup(name, out var value);
        return value;
    }

    // What is said before running of a field that with is given, in the words that running says it with.
    internal static Diagnostic UnknownFieldDiagnostic(string record, IReadOnlyList<string> fields, KeywordValue key)
    {
        var name = key.ToSyntax();
        var near = Suggest.Similar(name, [.. fields.Select(f => ":" + f)]).ToList();
        return new Diagnostic("Unknown field")
        {
            Primary = new Label(default, $"{Inference.Article(record.ToString())} has no {name}"),
            Hint = FieldHint(record, fields, name),
            Fixes = FixEdits.Renames(key.Position, name, near)
        };
    }

    private static string FieldHint(string record, IReadOnlyList<string> written, string name)
    {
        var fields = written.Select(f => ":" + f).ToList();
        return Suggest.DidYouMean(Suggest.Similar(name, fields))
            ?? (fields.Count == 0 ? $"{record} has no fields." : $"Its fields are {Suggest.Join(fields)}.");
    }

    private static EvalException UnknownField(string caller, KeywordValue key, RecordType type, int argument)
    {
        var name = key.ToSyntax();
        var hint = FieldHint(type.Name, type.Fields, name);
        return EvalException.Blaming($"{caller}: {type.Name} has no field {name}",
            new Blame(argument, caller, type.Name, key)
            {
                Fault = ("Unknown field", $"{Inference.Article(type.Name)} has no {name}"),
                Hint = hint,
                LabelsCall = argument == 0
            });
    }

    private static EvalException NotAMap(KeywordValue key, SExprBase collection)
    {
        var name = key.ToSyntax();
        var hint = collection is ISequence && Sequences.IsSequence(collection)
            ? $"To get {name} from each item, use map, as in (map {name} items)."
            : $"{name} looks itself up in a map, as in ({name} {{{name} 1}}).";
        return EvalException.Blaming($"{name}: expected a map, got {collection.ToSyntax()}",
            new Blame(0, name, "hash-map", collection) { Hint = hint, LabelsCall = true });
    }

    private static SExprBase ItemAt(VectorValue vector, SExprBase index, List? call, SourcePosition at)
    {
        var place = index switch
        {
            ByteValue b => b.Value,
            IntValue i => i.Value,
            // One outside the vector is out of range however far it is, so it can be brought to just outside.
            BigIntValue b => (long)BigInteger.Clamp(b.Value, -1, vector.Count),
            _ => throw PlaceIn(EvalException.Blaming($"A vector's index is an Integer, got {index.ToSyntax()}",
                new Blame(0, "a vector", "Integer", index)
                {
                    Fault = ("Type mismatch", $"this is {Blame.Describe(index)}, not an index"),
                    Hint = "A vector is read by index, counting from 0, as in ([10 20] 1).",
                    LabelsCall = true
                }), call, at)
        };
        if (place >= 0 && place < vector.Count) return vector[(int)place];

        var items = Suggest.Plural(vector.Count, "item");
        throw PlaceIn(EvalException.Blaming($"Index {index.ToSyntax()} is out of range for a vector of {items}",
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
            }), call, at);
    }
}
