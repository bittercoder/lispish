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
    private const int MostTrees = 30_000;
    private const int LongestText = 200;

    private readonly List<RecordedTree> _trees = [];
    private readonly Dictionary<string, int> _known = new(StringComparer.Ordinal);
    // Only for values in which nothing can change.
    private readonly Dictionary<SExprBase, int> _unchanging = new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<RecordedTree> Trees => _trees;

    // Null once there are so many trees that the recording would be too big to send.
    public int? Add(SExprBase value) =>
        Debugger.Quietly(() => _trees.Count < MostTrees ? Walk(value, 0).Tree : (int?)null);

    private (int Tree, bool Unchanging, bool Cut) Walk(SExprBase value, int depth)
    {
        if (_unchanging.TryGetValue(value, out var known)) return (known, true, false);

        var (kind, members, count, name) = Apart(value);
        var (unchanging, cut) = (value is not (DotNetObject or LazySeq or ConsSequence), false);
        RecordedTree tree;
        if (members is null || depth == Deepest)
        {
            cut = members is not null;
            tree = new RecordedTree(cut ? "opaque" : kind, Shown(value), null, 0, null);
        }
        else
        {
            var parts = new List<RecordedPart>();
            foreach (var (key, part, before, after) in members)
            {
                var walked = Walk(part, depth + 1);
                (unchanging, cut) = (unchanging && walked.Unchanging, cut || walked.Cut);
                parts.Add(new RecordedPart(key, walked.Tree, before, after));
            }

            tree = new RecordedTree(kind, Shown(value), parts, count, name);
        }

        var id = Keep(tree);
        // A tree that stopped at the depth limit would go deeper if its value were met again nearer the top.
        if (unchanging && !cut) _unchanging[value] = id;
        return (id, unchanging, cut);
    }

    private int Keep(RecordedTree tree)
    {
        var key = new StringBuilder().Append(tree.Kind).Append('\0').Append(tree.Text).Append('\0')
            .Append(tree.Name).Append('\0').Append(tree.Count);
        foreach (var part in tree.Parts ?? [])
            key.Append('\0').Append(part.Key).Append('\0').Append(part.Tree).Append('\0').Append(part.Before);
        var text = key.ToString();
        if (_known.TryGetValue(text, out var id)) return id;

        _trees.Add(tree);
        return _known[text] = _trees.Count - 1;
    }

    private static string Shown(SExprBase value) => Blamed.ShownWithin(value, LongestText);

    // Something in a value, and how a program gets at it.
    private sealed record Member(string Key, SExprBase Value, string? Before = null, string? After = null);

    // No members is a value with no inside. A count of -1 is one whose end is not known.
    private sealed record Shape(string Kind, IEnumerable<Member>? Members = null, int Count = 0, string? Name = null);

    private static readonly Shape Opaque = new("opaque");

    private static Shape Apart(SExprBase value) => value switch
    {
        VectorValue vector => new("vector", Numbered(vector.Items, "get"), vector.Items.Length),
        List list => new("list", Numbered(list, "nth"), list.Count),
        MapValue map => new("map", Keyed(map.Items.Select(e => (e.Key, e.Value))), map.Items.Count),
        SetValue set => new("set", InOrder(set.Items), set.Items.Count),
        RecordValue { Type.Printer: null } record =>
            new("record", Fields(record), record.Values.Length, record.Type.Name),
        ISequence sequence when value is not RecordValue => Produced(sequence),
        DotNetObject o => ApartDotNet(o.Value),
        StringValue => new("string"),
        _ => value.ToSyntax().StartsWith("#<", StringComparison.Ordinal) ? Opaque : new("atom"),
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
            return Opaque;
        }

        // Reading a property runs code, so it is only done for types of .NET's own whose properties do nothing else.
        if (value is not (DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan)
            || Inspect.Children(new DotNetObject(value)) is not { } children)
            return Opaque;

        return new("object", children.Select(c => new Member(c.Name, c.Value, $"(.{c.Name} ", ")")), children.Count,
            type.Name);
    }

    private static IEnumerable<Member> Numbered(IEnumerable<SExprBase> items, string function) =>
        items.Take(MostParts).Select((item, i) => new Member($"{i}", item, $"({function} ", $" {i})"));

    // Maps and sets are kept in no order of their own, so they are put in that of what is written.
    private static List<Member> Keyed(IEnumerable<(SExprBase Key, SExprBase Value)> entries) =>
    [
        .. entries.Select(e => (Key: Shown(e.Key), e.Value, Code: CodeFor(e.Key)))
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .Take(MostParts)
            .Select(e => e.Code is null
                ? new Member(e.Key, e.Value)
                : new Member(e.Key, e.Value, "(get ", $" {e.Code})")),
    ];

    private static List<Member> InOrder(IEnumerable<SExprBase> items) =>
    [
        .. items.OrderBy(Shown, StringComparer.Ordinal).Take(MostParts).Select((item, i) => new Member($"{i}", item)),
    ];

    private static IEnumerable<Member> Fields(RecordValue record) =>
        record.Values.Take(MostParts).Select((value, i) =>
            new Member($":{record.Type.Fields[i]}", value, $"({record.Type.Name}-{record.Type.Fields[i]} ", ")"));

    // Only what has been produced is read, as producing more could go on for ever, or do something.
    private static Shape Produced(ISequence sequence)
    {
        var items = new List<SExprBase>();
        while (items.Count <= MostParts)
        {
            if (sequence is LazySeq lazy)
            {
                if (lazy.Produced is not { } produced) break;
                sequence = produced;
                continue;
            }

            if (!sequence.TryUncons(out var item, out sequence))
                return new("list", Numbered(items, "nth"), items.Count);
            items.Add(item);
        }

        return new("list", Numbered(items, "nth"), -1);
    }

    // How a key is written in a program, where it can be.
    private static string? CodeFor(SExprBase key) => key switch
    {
        Symbol symbol => $"'{symbol.Name}",
        KeywordValue or StringValue or IntValue or NilValue or BooleanValue => key.ToSyntax(),
        VectorValue vector when vector.Items.Select(CodeFor).ToList() is var codes && codes.All(c => c is not null) =>
            $"[{string.Join(' ', codes)}]",
        _ => null,
    };
}
