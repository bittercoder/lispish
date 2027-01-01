namespace Lispish;

// What Effects.lsp says of the built-in names.
internal static class EffectTable
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Marks = new(Read);

    // "pure", "reads", "effects" or "repeats"; null for a name that is not marked.
    public static string? Of(string name) => Marks.Value.GetValueOrDefault(name);

    private static IReadOnlyDictionary<string, string> Read()
    {
        using var stream = typeof(EffectTable).Assembly.GetManifestResourceStream("Lispish.Effects.lsp")!;
        using var reader = new StreamReader(stream);
        var marks = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var form in Parser.ParseAll(reader.ReadToEnd()).Cast<List>().Select(quoted => (List)quoted.ToArray()[1]))
            foreach (var name in form.Rest)
                marks.Add(name.ToSyntax(), form.First.ToSyntax());
        return marks;
    }
}
