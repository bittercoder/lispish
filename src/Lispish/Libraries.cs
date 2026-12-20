namespace Lispish;

/// <summary>
/// The modules that ship inside the assembly, as the core library does, but that a program asks for with require: lib/*.lsp.
/// They have no file, so each has a made-up path in a folder of its own, which is what an error in one is shown with.
/// </summary>
internal static class Libraries
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "lispish-lib");

    /// <summary>The path a library is known by, if one is called this, as a file name (common-lisp.lsp).</summary>
    public static string? PathOf(string file) =>
        file.IndexOfAny(['/', '\\']) < 0 && Exists(file) ? Path.Combine(Folder, file) : null;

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
