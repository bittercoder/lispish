using System.Collections;

namespace Lispish;

internal enum ContentsKind { List, Vector, Map, Set, Record }

// Items may be read from a collection as they are enumerated, so enumerating can throw InvalidOperationException if
// another thread is changing it. Count is -1 where the end of a sequence was not reached. Name is the record's type.
// A .NET list is shown as a vector, but get does not reach into it.
internal sealed record Contents(
    ContentsKind Kind, IEnumerable<(SExprBase? Key, SExprBase Value)> Items, int Count, string? Name = null)
{
    public bool FromDotNet { get; init; }
}

// What a debugger can open in a value. Finding it runs none of the program's code and produces no more of a sequence.
internal static class ValueContents
{
    // Null for a value that is not a collection or a record. most limits what is read of a sequence or of anything else
    // with an order, but not of a set or map that has none, so that the caller can sort it first.
    public static Contents? Of(SExprBase value, int most) => value switch
    {
        VectorValue vector => new(ContentsKind.Vector, Unkeyed(vector.Items.Take(most)), vector.Items.Length),
        List list => new(ContentsKind.List, Unkeyed(list.Take(most)), list.Count),
        MapValue map => new(ContentsKind.Map, map.Items.Select(e => ((SExprBase?)e.Key, e.Value)), map.Items.Count),
        SetValue set => new(ContentsKind.Set, Unkeyed(set.Items), set.Items.Count),
        RecordValue { Type.Printer: null } record => new(
            ContentsKind.Record,
            record.Values.Take(most).Select((v, i) => ((SExprBase?)new KeywordValue(record.Type.Fields[i]), v)),
            record.Values.Length, record.Type.Name),
        ISequence sequence when ProducedItems.IsPlain(value) => Produced(sequence, most),
        DotNetObject o => OfDotNet(o.Value, most),
        _ => null,
    };

    private static IEnumerable<(SExprBase?, SExprBase)> Unkeyed(IEnumerable<SExprBase> items) =>
        items.Select(item => ((SExprBase?)null, item));

    private static Contents Produced(ISequence sequence, int most)
    {
        var items = new List<SExprBase>();
        var ended = true;
        foreach (var item in ProducedItems.Of(sequence))
        {
            if (item is null || items.Count == most)
            {
                ended = false;
                break;
            }

            items.Add(item);
        }

        return new Contents(ContentsKind.List, Unkeyed(items), ended ? items.Count : -1);
    }

    private static Contents? OfDotNet(object value, int most)
    {
        var type = value.GetType();
        return value switch
        {
            IDictionary dictionary => new(
                ContentsKind.Map,
                Entries(dictionary).Take(most)
                    .Select(e => ((SExprBase?)Evaluator.FromDotNet(e.Key), Evaluator.FromDotNet(e.Value))),
                dictionary.Count),
            IList list => new(
                ContentsKind.Vector, Unkeyed(list.Cast<object?>().Take(most).Select(Evaluator.FromDotNet)), list.Count)
            {
                FromDotNet = true,
            },
            IEnumerable set when type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>) =>
                Set(set.Cast<object?>().Select(Evaluator.FromDotNet).ToList()),
            _ => null,
        };

        static Contents Set(List<SExprBase> members) => new(ContentsKind.Set, Unkeyed(members), members.Count);
    }

    private static IEnumerable<DictionaryEntry> Entries(IDictionary dictionary)
    {
        var entries = dictionary.GetEnumerator();
        while (entries.MoveNext()) yield return entries.Entry;
    }
}
