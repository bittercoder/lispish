using System.Collections.Concurrent;

namespace Lispish;

// Namespaces imported for their extension methods, one instance for each set of names, so that .Member can find its
// function by reference without joining the names at each use. It holds only strings, so it keeps no assembly loaded.
internal sealed class ImportSet
{
    private static readonly ConcurrentDictionary<string, ImportSet> All = new(StringComparer.Ordinal);

    public static readonly ImportSet Empty = Of([]);

    private readonly ConcurrentDictionary<ImportSet, ImportSet> _unions = new();

    private ImportSet(string[] spaces) => Spaces = spaces;

    /// <summary>The names in order. Shared, so they must not be changed.</summary>
    public string[] Spaces { get; }

    public ImportSet With(string space) => Of(Spaces.Append(space));

    public ImportSet Union(ImportSet other) =>
        other == this || other == Empty ? this
        : this == Empty ? other
        : _unions.GetOrAdd(other, static (other, self) => Of(self.Spaces.Concat(other.Spaces)), this);

    private static ImportSet Of(IEnumerable<string> spaces)
    {
        var sorted = spaces.Distinct().Order(StringComparer.Ordinal).ToArray();
        return All.GetOrAdd(string.Join(';', sorted), static (_, names) => new ImportSet(names), sorted);
    }
}
