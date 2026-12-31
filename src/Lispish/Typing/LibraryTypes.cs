namespace Lispish;

// The types of what the language provides, read from LibraryTypes.lsp. They describe: each function checks its own
// arguments, so a call pays nothing for them.
internal static class LibraryTypes
{
    private sealed record Entry(IReadOnlyDictionary<string, TypeExpr> Parameters, TypeExpr? Result);

    private static readonly Lazy<IReadOnlyDictionary<string, Entry>> Entries = new(Read);

    /// <summary>The names that have types, each with the parameters that are given one.</summary>
    public static IEnumerable<(string Name, IEnumerable<string> Parameters)> Declared =>
        Entries.Value.Select(e => (e.Key, e.Value.Parameters.Keys));

    /// <summary>The signature with the types of the library's function of the name; as it was, if there are none.</summary>
    public static CallSignature Apply(string name, CallSignature signature)
    {
        if (!Entries.Value.TryGetValue(name, out var entry)) return signature;
        var typed = new CallSignature(signature.Name, signature.AsWritten.Select(p =>
            p.Type is null && entry.Parameters.TryGetValue(p.Name, out var type) ? p with { Type = type } : p))
        {
            TypeVariables = signature.TypeVariables, Result = signature.Result, Effect = signature.Effect,
            Knowledge = signature.Knowledge, Doc = signature.Doc, DefinedAt = signature.DefinedAt
        };
        return entry.Result is null ? typed : typed with { Result = entry.Result, Knowledge = Knowledge.Known };
    }

    private static IReadOnlyDictionary<string, Entry> Read()
    {
        using var stream = typeof(LibraryTypes).Assembly.GetManifestResourceStream("Lispish.LibraryTypes.lsp")!;
        using var reader = new StreamReader(stream);
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var form in Parser.ParseAll(reader.ReadToEnd()).Cast<List>())
        {
            var items = form.ToArray();
            var pairs = BindingList.Items(items[1])!.ToArray();
            var parameters = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
            for (var i = 0; i < pairs.Length; i += 2) parameters.Add(((Symbol)pairs[i]).Name, TypeSyntax.Read(pairs[i + 1]));
            entries.Add(((Symbol)items[0]).Name, new Entry(parameters, items.Length > 2 ? TypeSyntax.Read(items[2]) : null));
        }

        return entries;
    }
}
