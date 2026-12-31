namespace Lispish.LanguageServer;

// What a file and what it requires say of protocols, as read from their text.
internal sealed partial class Server
{
    // Every list within the forms of a file and of what it requires.
    private IEnumerable<List> ListsWithin(FileInfo file, SourceLists source)
    {
        var sources = file.Requires.Select(r => _workspace.Resolve(file, r)).OfType<FileInfo>()
            .Where(f => !f.IsBuiltIn).Select(Parsed).Prepend(source);
        foreach (var lists in sources)
        {
            IReadOnlyList<SExprBase> forms;
            try
            {
                forms = lists.Forms;
            }
            catch (ParseException)
            {
                continue;
            }

            var within = new Stack<List>(forms.OfType<List>());
            while (within.TryPop(out var list))
            {
                yield return list;
                foreach (var inner in list.OfType<List>()) within.Push(inner);
            }
        }
    }

    // The type that each function of a protocol is declared to return, as written.
    private SExprBase? ProtocolResult(FileInfo file, SourceLists source, string protocol, string function) =>
        ListsWithin(file, source)
            .Where(f => f is { Count: > 2, First: Symbol { Name: "defprotocol" } } && f[1] is Symbol name && name.Name == protocol)
            .SelectMany(f => f.Skip(2).OfType<List>())
            .Where(signature => signature is { Count: > 3, First: Symbol name } && name.Name == function)
            .Select(signature => signature[signature.Count - 2] is KeywordValue { Name: "returns" }
                ? signature[signature.Count - 1]
                : null)
            .FirstOrDefault();

    // The types, by the names that extend writes for them, that are given a protocol.
    private HashSet<string> Extended(FileInfo file, SourceLists source, string protocol) =>
    [
        .. ListsWithin(file, source)
            .Where(f => f is { Count: > 2, First: Symbol { Name: "extend" } } && f[2] is Symbol name
                        && name.Name.Split('/')[^1] == protocol)
            .Select(f => f[1].ToSyntax().Split('/')[^1])
    ];
}
