namespace Lispish;

/// <summary>
/// The part of the language that is written in itself: core.lsp, embedded in the assembly. Its code is given no source
/// positions, so that an error in it is reported where the program called it.
/// </summary>
internal static class Core
{
    public static IReadOnlyList<SExprBase> Definitions { get; } = Load();

    private static IReadOnlyList<SExprBase> Load()
    {
        using var stream = typeof(Core).Assembly.GetManifestResourceStream("Lispish.core.lsp")
            ?? throw new InvalidOperationException("The embedded resource Lispish.core.lsp is missing");
        using var reader = new StreamReader(stream);
        return [..Parser.ParseAll(reader.ReadToEnd()).Select(WithoutPositions)];
    }

    private static SExprBase WithoutPositions(SExprBase code)
    {
        if (code is AtomBase atom) return atom with { Position = default };
        if (code is not List list) return code;

        var result = List.Empty;
        foreach (var item in list.Reverse()) result = List.Cons(WithoutPositions(item), result);
        return result;
    }
}
