namespace Lispish;

/// <summary>The part of the language that is written in itself: core.lsp, embedded in the assembly.</summary>
internal static class Core
{
    public static IReadOnlyList<SExprBase> Definitions { get; } = Load();

    private static IReadOnlyList<SExprBase> Load()
    {
        using var stream = typeof(Core).Assembly.GetManifestResourceStream("Lispish.core.lsp")
            ?? throw new InvalidOperationException("The embedded resource Lispish.core.lsp is missing");
        using var reader = new StreamReader(stream);
        return Parser.ParseAll(reader.ReadToEnd());
    }
}
