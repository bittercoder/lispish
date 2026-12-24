namespace Lispish;

/// <summary>
/// Numbers the rows of key columns by the group they are in: rows with the same values in every key have one number, and
/// numbers are given in the order the groups first appear. A missing value is a value of its own. It remembers what it
/// has seen, so rows can be given to it a batch at a time.
/// </summary>
internal sealed class FrameGrouper(int keys)
{
    // One for each key column, which numbers what came before it together with its value.
    private readonly Key?[] _keys = new Key?[keys];

    public int Count { get; private set; }

    /// <summary>The group of each row. <paramref name="started"/> is given the rows that are the first of their group.</summary>
    public int[] Add(IReadOnlyList<FrameColumn> columns, int rows, List<int>? started = null)
    {
        var ids = new int[rows];
        for (var k = 0; k < columns.Count; k++)
            (_keys[k] ??= columns[k].NewGroupKey()).Number(columns[k], ids);

        for (var row = 0; row < rows; row++)
        {
            if (ids[row] < Count) continue;
            Count++;
            started?.Add(row);
        }

        // With no keys, every row is in one group.
        if (columns.Count == 0 && rows > 0 && Count == 0)
        {
            Count = 1;
            started?.Add(0);
        }

        return ids;
    }

    internal abstract class Key
    {
        /// <summary>Replaces what each row is numbered with the number of that together with its value here.</summary>
        public abstract void Number(FrameColumn column, int[] ids);
    }

    internal sealed class Key<T> : Key
    {
        private readonly Dictionary<(int, T), int> _values = [];
        private readonly Dictionary<int, int> _missing = [];
        private int _next;

        public override void Number(FrameColumn column, int[] ids)
        {
            var typed = (FrameColumn.TypedColumn<T>)column;
            var cells = typed.Cells;
            var missing = typed.Missing;
            for (var row = 0; row < ids.Length; row++)
            {
                if (!missing.IsEmpty && missing[row])
                {
                    if (!_missing.TryGetValue(ids[row], out var none)) _missing[ids[row]] = none = _next++;
                    ids[row] = none;
                    continue;
                }

                var key = (ids[row], cells[row]);
                if (!_values.TryGetValue(key, out var id)) _values[key] = id = _next++;
                ids[row] = id;
            }
        }
    }

    internal sealed class AnyKey : Key
    {
        private readonly Dictionary<(int, SExprBase), int> _values = [];
        private int _next;

        public override void Number(FrameColumn column, int[] ids)
        {
            for (var row = 0; row < ids.Length; row++)
            {
                var key = (ids[row], column[row]);
                if (!_values.TryGetValue(key, out var id)) _values[key] = id = _next++;
                ids[row] = id;
            }
        }
    }
}
