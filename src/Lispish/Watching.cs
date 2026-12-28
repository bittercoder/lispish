using System.Collections.Immutable;

namespace Lispish;

/// <summary>A value held by an atom, an agent or a tref, with what is asked before it changes and told after.</summary>
internal sealed class Watching
{
    private ImmutableList<(SExprBase Key, SExprBase Function)> _watches = [];

    public SExprBase? Validator { get; set; }

    /// <summary>The watches, in the order they were added.</summary>
    public ImmutableList<(SExprBase Key, SExprBase Function)> Watches => Volatile.Read(ref _watches);

    public void Add(SExprBase key, SExprBase function) => ImmutableInterlocked.Update(ref _watches, static (all, added) =>
        all.FindIndex(w => w.Key.Equals(added.key)) is var i && i < 0 ? all.Add(added) : all.SetItem(i, added), (key, function));

    public void Remove(SExprBase key) => ImmutableInterlocked.Update(ref _watches,
        static (all, gone) => all.RemoveAll(w => w.Key.Equals(gone)), key);
}
