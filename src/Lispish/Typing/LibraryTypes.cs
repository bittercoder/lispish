namespace Lispish;

// The types of what the language provides, read from the *Types*.lsp tables: functions, modules, and forms and macros.
// They describe: each checks its own arguments, so a call pays nothing for them.
internal static class LibraryTypes
{
    private sealed record Entry(IReadOnlyDictionary<string, TypeExpr> Parameters, TypeExpr? Result, IReadOnlyList<string> Variables);

    private static readonly Lazy<IReadOnlyDictionary<string, Entry>> Entries = new(Read);

    /// <summary>The names that have types, each with the parameters that are given one.</summary>
    public static IEnumerable<(string Name, IEnumerable<string> Parameters)> Declared =>
        Entries.Value.Select(e => (e.Key, e.Value.Parameters.Keys));

    /// <summary>The signature with the types of what the language has by the name; as it was, if there are none.</summary>
    public static CallSignature Apply(string name, CallSignature signature)
    {
        if (!Entries.Value.TryGetValue(name, out var entry)) return signature;
        var typed = signature.With(signature.AsWritten.Select(p =>
            p.Type is null && entry.Parameters.TryGetValue(p.Name, out var type) ? p with { Type = type } : p));
        // What the program could declare is not for it to write on the language's own.
        return (typed with { CanDeclareResult = false, TypeVariables = entry.Variables }).Returning(entry.Result);
    }

    private static IReadOnlyDictionary<string, Entry> Read()
    {
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var table in (string[])["Lispish.LibraryTypes.lsp", "Lispish.ModuleTypes.lsp", "Lispish.LibraryTypes.Frames.lsp", "Lispish.FormTypes.lsp"])
        {
            using var stream = typeof(LibraryTypes).Assembly.GetManifestResourceStream(table)!;
            using var reader = new StreamReader(stream);
            foreach (var form in Parser.ParseAll(reader.ReadToEnd()).Cast<List>()) Add(entries, form);
        }

        return entries;
    }

    private static void Add(Dictionary<string, Entry> entries, List form)
    {
        var items = form.ToArray();
        var pairs = BindingList.Items(items[1])!.ToArray();
        var parameters = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
        var (name, variables) = GenericName.Split(((Symbol)items[0]).Name);
        TypeExpr Named(Symbol symbol) => variables.Contains(symbol.Name)
            ? new TypeVariable(symbol.Name)
            : new NamedType(TypeSyntax.Canonical(symbol.Name));
        // A part's name that is no symbol, such as ".Method", is written as a string.
        for (var i = 0; i < pairs.Length; i += 2)
            parameters.Add(pairs[i] is StringValue text ? text.Value : ((Symbol)pairs[i]).Name, TypeSyntax.Read(pairs[i + 1], Named));
        entries.Add(name, new Entry(parameters, items.Length > 2 ? TypeSyntax.Read(items[2], Named) : null, variables));
    }
}
