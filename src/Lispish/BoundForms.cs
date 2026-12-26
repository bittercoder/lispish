namespace Lispish;

/// <summary>
/// The names of special forms that something has been bound to in the scopes of one evaluator. A list that starts with
/// one of them has to be looked up to know whether it is the form, and no other has to be.
/// </summary>
internal sealed class BoundForms
{
    // By the name's number. Replaced when it grows, so that reading takes no lock.
    private volatile bool[] _bound = [];
    private int _version;

    /// <summary>Changes when a list may have come to mean something else, for what was found in one to be found again.</summary>
    public int Version => Volatile.Read(ref _version);

    public bool Has(int id)
    {
        var bound = _bound;
        return (uint)id < (uint)bound.Length && bound[id];
    }

    /// <summary>Notes a binding. A top scope's may change what code that has already been read means.</summary>
    public void Add(int id, bool top)
    {
        if (!top && Has(id)) return;
        lock (this)
        {
            if (id >= _bound.Length)
            {
                var grown = new bool[id + 16];
                _bound.CopyTo(grown, 0);
                _bound = grown;
            }

            _bound[id] = true;
        }

        Interlocked.Increment(ref _version);
    }
}
