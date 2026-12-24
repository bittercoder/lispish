namespace Lispish;

/// <summary>
/// The modules that ship inside the assembly, as the core library does, but that a program asks for with require: lib/*.lsp.
/// A program names one <c>lispish.</c> and then its file (lispish.common-lisp is lib/common-lisp.lsp), and names that start
/// that way are reserved for them.
/// They have no file, so each has a made-up path in a folder of its own, which is what an error in one is shown with.
/// </summary>
internal static class Libraries
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "lispish-lib");

    private const string Prefix = "lispish.";

    /// <summary>Whether a module name is one that only a library may have.</summary>
    public static bool IsReserved(string module) => module.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The path a library is known by, if one is called this, as a module name (lispish.common-lisp).</summary>
    public static string? PathOf(string module) =>
        IsReserved(module) && module.IndexOfAny(['/', '\\']) < 0 && module[Prefix.Length..] + ".lsp" is var file && Exists(file)
            ? Path.Combine(Folder, file)
            : null;

    /// <summary>The names of the libraries, in order.</summary>
    public static IEnumerable<string> Names =>
        typeof(Libraries).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Name(""), StringComparison.Ordinal))
            .Select(n => Prefix + n[Name("").Length..^".lsp".Length])
            .Order(StringComparer.Ordinal);

    /// <summary>The library someone may have meant by a path or a name that leads to no file (frames.lsp, frames), if any.</summary>
    public static string? MeantBy(string written)
    {
        var name = written.EndsWith(".lsp", StringComparison.Ordinal) ? written[..^".lsp".Length] : written;
        if (!IsReserved(name)) name = Prefix + name;
        return PathOf(name) is null ? null : name;
    }

    public static bool IsLibrary(string path) => Path.GetDirectoryName(path) == Folder;

    public static string Read(string path)
    {
        using var stream = typeof(Libraries).Assembly.GetManifestResourceStream(Name(Path.GetFileName(path)))!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The file name of a library, from the path it is known by.</summary>
    internal static string FileOf(string path) => Path.GetFileName(path);

    private static bool Exists(string file) => typeof(Libraries).Assembly.GetManifestResourceInfo(Name(file)) is not null;

    private static string Name(string file) => "Lispish.lib." + file;
}
