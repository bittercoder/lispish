namespace Lispish.LanguageServer;

// The lists of one text as the evaluator reads them, with the positions that its diagnostics are made of, found by the
// offset each is written at. It is read where first asked for.
internal sealed class SourceLists(string text)
{
    private IReadOnlyList<SExprBase>? _forms;
    private Dictionary<int, List>? _at;
    private bool? _needs;

    /// <exception cref="ParseException">The text does not parse.</exception>
    public IReadOnlyList<SExprBase> Forms => _forms ??= SourceStore.Parse(text);

    /// <summary>Whether the text is of a core file, which begins by saying what others it needs.</summary>
    public bool Needs => _needs ??= Forms is [List { IsEmpty: false, First: Symbol { Name: "needs" } }, ..];

    public List? At(int offset)
    {
        if (_at is null)
        {
            _at = [];
            var index = new TextIndex(text);
            var pending = new Stack<SExprBase>(Forms);
            while (pending.TryPop(out var code))
                // Lists are found in vectors, sets and maps too, as in the bindings of a let.
                switch (code)
                {
                    case List { IsEmpty: false } list:
                        if (list.Position.IsKnown) _at.TryAdd(index.Offset(list.Position), list);
                        foreach (var item in list) pending.Push(item);
                        break;
                    case VectorValue vector:
                        foreach (var item in vector.Items) pending.Push(item);
                        break;
                    case SetValue set:
                        foreach (var item in set.Items) pending.Push(item);
                        break;
                    case MapValue map:
                        foreach (var entry in map.Items)
                        {
                            pending.Push(entry.Key);
                            pending.Push(entry.Value);
                        }

                        break;
                }
        }

        return _at.GetValueOrDefault(offset);
    }
}
