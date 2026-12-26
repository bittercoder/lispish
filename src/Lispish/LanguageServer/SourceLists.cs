namespace Lispish.LanguageServer;

// The lists of one text as the evaluator reads them, with the positions that its diagnostics are made of, found by the
// offset each is written at. It is read where first asked for.
internal sealed class SourceLists(string text)
{
    private IReadOnlyList<SExprBase>? _forms;
    private Dictionary<int, List>? _at;

    /// <exception cref="ParseException">The text does not parse.</exception>
    public IReadOnlyList<SExprBase> Forms => _forms ??= SourceStore.Parse(text);

    public List? At(int offset)
    {
        if (_at is null)
        {
            _at = [];
            var index = new TextIndex(text);
            var pending = new Stack<SExprBase>(Forms);
            while (pending.TryPop(out var code))
                if (code is List { IsEmpty: false } list)
                {
                    if (list.Position.IsKnown) _at.TryAdd(index.Offset(list.Position), list);
                    foreach (var item in list) pending.Push(item);
                }
        }

        return _at.GetValueOrDefault(offset);
    }
}
