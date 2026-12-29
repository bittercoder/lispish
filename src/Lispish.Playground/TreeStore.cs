using System.Collections;
using System.Text;
using Lispish.DebugAdapter;

namespace Lispish.Playground;

// Takes the values of a recording apart. Trees that are alike are kept once, so that a value which stays the same from
// step to step costs one tree, and so that the page can tell that a value changed by its tree being another one.
internal sealed class TreeStore
{
    private const int MostParts = 200;
    private const int Deepest = 8;
    // A recording is sent to the page whole, so both the trees and what is in them are counted.
    private const int MostTrees = 30_000;
    private const int MostPartsInAll = 300_000;
    private const int LongestText = 200;

    private readonly List<RecordedTree> _trees = [];
    private readonly Dictionary<RecordedTree, int> _known = new(Alike.Instance);
    // Only for values in which nothing can change.
    private readonly Dictionary<SExprBase, int> _unchanging = new(ReferenceEqualityComparer.Instance);
    private int _parts;

    public IReadOnlyList<RecordedTree> Trees => _trees;

    private bool Full => _trees.Count >= MostTrees || _parts >= MostPartsInAll;

    // Null once there are so many trees that the recording would be too big to send.
    public int? Add(SExprBase value) => Debugger.Quietly(() => Full ? (int?)null : Walk(value, 0).Tree);

    // Reusable is false for a tree that may be another one the next time its value is met.
    private (int Tree, bool Reusable) Walk(SExprBase value, int depth)
    {
        if (_unchanging.TryGetValue(value, out var known)) return (known, true);

        var shape = depth < Deepest && !Full ? Apart(value) : Closed;
        var reusable = value is not DotNetObject;
        List<RecordedPart>? parts = null;
        if (shape.Members is { } members)
        {
            parts = [];
            foreach (var (key, part, before, after) in members)
            {
                var walked = Walk(part, depth + 1);
                reusable &= walked.Reusable;
                parts.Add(new RecordedPart(key, walked.Tree, before, after));
            }
        }

        // More of a sequence may have been produced by the next step.
        if (shape.Count < 0) reusable = false;
        // Deeper down, or once there is no more room, a value is not taken apart as it would be elsewhere.
        if (shape == Closed) reusable = false;

        var text = Shown(value);
        var id = Keep(new RecordedTree(shape.Kind, text, parts, shape.Count, shape.Name)
        {
            Shorthand = value is List && !text.StartsWith('('),
        });
        if (reusable) _unchanging[value] = id;
        return (id, reusable);
    }

    private int Keep(RecordedTree tree)
    {
        if (_known.TryGetValue(tree, out var id)) return id;

        _trees.Add(tree);
        _parts += tree.Parts?.Count ?? 0;
        return _known[tree] = _trees.Count - 1;
    }

    // Records compare their lists by reference, so the parts are compared here.
    private sealed class Alike : IEqualityComparer<RecordedTree>
    {
        public static readonly Alike Instance = new();

        public bool Equals(RecordedTree? x, RecordedTree? y) =>
            x!.Kind == y!.Kind && x.Text == y.Text && x.Name == y.Name && x.Count == y.Count
            && (x.Parts ?? []).SequenceEqual(y.Parts ?? []);

        public int GetHashCode(RecordedTree tree)
        {
            var hash = new HashCode();
            hash.Add(tree.Text);
            foreach (var part in tree.Parts ?? []) hash.Add(part);
            return hash.ToHashCode();
        }
    }

    private static string Shown(SExprBase value) => Blamed.ShownWithin(value, LongestText);

    // Something in a value, and how a program gets at it.
    private sealed record Member(string Key, SExprBase Value, string? Before = null, string? After = null);

    // No members is a value with no inside. A count of -1 is one whose end is not known.
    private sealed record Shape(string Kind, IEnumerable<Member>? Members = null, int Count = 0, string? Name = null);

    private static readonly Shape Leaf = new("value");
    private static readonly Shape Closed = new("value");

    private static Shape Apart(SExprBase value) => value switch
    {
        VectorValue vector => new("vector", Numbered(vector.Items, "get"), vector.Items.Length),
        List list => new("list", Numbered(list, "nth"), list.Count),
        MapValue map => new("map", Keyed(map.Items.Select(e => (e.Key, e.Value))), map.Items.Count),
        SetValue set => new("set", InOrder(set.Items), set.Items.Count),
        RecordValue { Type.Printer: null } record =>
            new("record", Fields(record), record.Values.Length, record.Type.Name),
        ISequence sequence when ProducedItems.IsPlain(value) => Produced(sequence),
        DotNetObject o => ApartDotNet(o.Value),
        _ => Leaf,
    };

    private static Shape ApartDotNet(object value)
    {
        var type = value.GetType();
        // A process may be changing the collection while it is read.
        try
        {
            switch (value)
            {
                case IDictionary dictionary:
                    var entries = dictionary.Keys.Cast<object>().Take(MostParts)
                        .Select(key => (Evaluator.FromDotNet(key), Evaluator.FromDotNet(dictionary[key]))).ToList();
                    return new("map", Keyed(entries), dictionary.Count);
                case IList list:
                    var items = list.Cast<object?>().Take(MostParts).Select(Evaluator.FromDotNet).ToList();
                    return new("vector", Numbered(items, "nth"), list.Count);
                case IEnumerable set when type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>):
                    var members = set.Cast<object?>().Select(Evaluator.FromDotNet).ToList();
                    return new("set", InOrder(members), members.Count);
            }
        }
        catch (InvalidOperationException)
        {
            return Leaf;
        }

        // Reading a property runs code, so it is only done for types of .NET's own whose properties do nothing else.
        if (value is not (DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan)
            || Inspect.Children(new DotNetObject(value)) is not { } children)
            return Leaf;

        return new("object", children.Select(c => new Member(c.Name, c.Value, $"(.{c.Name} ", ")")), children.Count,
            type.Name);
    }

    private static IEnumerable<Member> Numbered(IEnumerable<SExprBase> items, string function) =>
        items.Take(MostParts).Select((item, i) => new Member($"{i}", item, $"({function} ", $" {i})"));

    // Maps and sets are kept in no order of their own, so they are put in that of what is written.
    private static List<Member> Keyed(IEnumerable<(SExprBase Key, SExprBase Value)> entries) =>
    [
        .. entries.Select(e => (Code: e.Key, Key: Shown(e.Key), e.Value))
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .Take(MostParts)
            .Select(e => CodeFor(e.Code) is { } code
                ? new Member(e.Key, e.Value, "(get ", $" {code})")
                : new Member(e.Key, e.Value)),
    ];

    private static List<Member> InOrder(IEnumerable<SExprBase> items) =>
    [
        .. items.OrderBy(Shown, StringComparer.Ordinal).Take(MostParts).Select((item, i) => new Member($"{i}", item)),
    ];

    private static IEnumerable<Member> Fields(RecordValue record) =>
        record.Values.Take(MostParts).Select((value, i) =>
            new Member($":{record.Type.Fields[i]}", value, $"({record.Type.Name}-{record.Type.Fields[i]} ", ")"));

    private static Shape Produced(ISequence sequence)
    {
        var items = new List<SExprBase>();
        foreach (var item in ProducedItems.Of(sequence))
        {
            if (item is null || items.Count > MostParts) return new("list", Numbered(items, "nth"), -1);
            items.Add(item);
        }

        return new("list", Numbered(items, "nth"), items.Count);
    }

    // How a key is written in a program, where it can be.
    private static string? CodeFor(SExprBase key) => key switch
    {
        Symbol symbol => $"'{symbol.ToSyntax()}",
        KeywordValue or StringValue or IntValue or NilValue or BooleanValue => key.ToSyntax(),
        VectorValue vector when vector.Items.Select(CodeFor).ToList() is var codes && codes.All(c => c is not null) =>
            $"[{string.Join(' ', codes)}]",
        _ => null,
    };
}
