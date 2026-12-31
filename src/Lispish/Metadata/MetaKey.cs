using System.Collections.Immutable;

namespace Lispish;

/// <summary>A key that <c>(defmeta name [parameter...] :on targets)</c> declares, for metadata of definitions.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record MetaKey(string Name, ClosureValue Shape, ImmutableArray<string> Targets, bool Repeats) : AtomBase
{
    internal override string KindName => "MetaKey";

    public string? Doc => Shape.Doc;

    public override string ToSyntax() => $"#<meta-key {Name}>";
}

/// <summary>The metadata of one definition: what each key was given, and that of its fields or parameters.</summary>
internal sealed class MetaSet
{
    public List<(MetaKey Key, SExprBase Value)> Entries { get; } = [];

    public Dictionary<string, MetaSet> Members { get; } = new(StringComparer.Ordinal);

    public bool IsEmpty => Entries.Count == 0 && Members.Values.All(m => m.IsEmpty);

    public MetaSet Member(string name) => Members.TryGetValue(name, out var found) ? found : Members[name] = new();

    public bool Has(MetaKey key) => Entries.Any(e => ReferenceEquals(e.Key, key));

    /// <summary>Adds what an overload says to what the others of its name say; the first says what a key was given.</summary>
    public void Add(MetaSet other)
    {
        var taken = Entries.Where(e => !e.Key.Repeats).Select(e => e.Key).ToHashSet(ReferenceEqualityComparer.Instance);
        Entries.AddRange(other.Entries.Where(e => !taken.Contains(e.Key)));
        foreach (var (name, member) in other.Members) Member(name).Add(member);
    }

    /// <summary>What a key was given: its values, a vector of them where it repeats, or nil.</summary>
    public SExprBase Of(MetaKey key)
    {
        var found = Entries.Where(e => ReferenceEquals(e.Key, key)).Select(e => e.Value).ToList();
        return found.Count == 0 ? NilValue.Instance : key.Repeats ? VectorValue.Of(found) : found[0];
    }
}
