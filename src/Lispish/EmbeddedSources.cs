namespace Lispish;

/// <summary>
/// The source text of the files that ship inside the assembly, the core library and the libraries a program can
/// require, named as a debugger shows them: <c>lispish-embedded:/core/name.lsp</c> and <c>lispish-embedded:/lib/name.lsp</c>.
/// </summary>
public static class EmbeddedSources
{
    public const string Scheme = "lispish-embedded:";
    private const string CoreFolder = "/core/";
    private const string LibFolder = "/lib/";

    internal static string CoreId(string name) => $"{Scheme}{CoreFolder}{name}.lsp";

    /// <summary>The name a library is shown with, from the path that require knows it by.</summary>
    internal static string IdOf(string libraryPath) => $"{Scheme}{LibFolder}{Libraries.FileOf(libraryPath)}";

    public static bool IsEmbedded(string? id) => id is not null && id.StartsWith(Scheme, StringComparison.Ordinal);

    /// <summary>The text of an embedded file, or null if there is none called this.</summary>
    public static string? Read(string id)
    {
        if (!IsEmbedded(id)) return null;
        var rest = id[Scheme.Length..];
        var resource = rest.StartsWith(CoreFolder, StringComparison.Ordinal) ? "Lispish.core." + rest[CoreFolder.Length..]
            : rest.StartsWith(LibFolder, StringComparison.Ordinal) ? "Lispish.lib." + rest[LibFolder.Length..]
            : null;
        if (resource is null || resource.IndexOfAny(['/', '\\']) >= 0) return null;
        using var stream = typeof(EmbeddedSources).Assembly.GetManifestResourceStream(resource);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The ids of every embedded file.</summary>
    public static IEnumerable<string> All() =>
        typeof(EmbeddedSources).Assembly.GetManifestResourceNames().Select(n =>
            n.StartsWith("Lispish.core.", StringComparison.Ordinal) ? $"{Scheme}{CoreFolder}{n["Lispish.core.".Length..]}"
            : n.StartsWith("Lispish.lib.", StringComparison.Ordinal) ? $"{Scheme}{LibFolder}{n["Lispish.lib.".Length..]}"
            : null).OfType<string>();
}
