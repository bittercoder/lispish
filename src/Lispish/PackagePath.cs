using System.Collections.Concurrent;

namespace Lispish;

/// <summary>
/// The names of the files that are inside packages, such as <c>package:Acme.Strings/1.0.0/acme/strings.lsp</c>. There is
/// no such file on disk: errors show the name, and require and load read the text that was kept under it.
/// </summary>
internal static class PackagePath
{
    public const string Scheme = "package:";

    private static readonly ConcurrentDictionary<string, string> Texts = new(StringComparer.Ordinal);

    public static bool Is(string? path) => path is not null && path.StartsWith(Scheme, StringComparison.Ordinal);

    public static string Of(string id, string version, string file) => $"{Scheme}{id}/{version}/{file}";

    public static void Keep(string path, string text) => Texts[path] = text;

    public static string? Read(string path) => Texts.GetValueOrDefault(path);

    /// <summary>The paths of the files of a package that have been kept.</summary>
    public static IEnumerable<string> FilesOf(string id, string version) =>
        Texts.Keys.Where(path => path.StartsWith(Of(id, version, ""), StringComparison.Ordinal));

    /// <summary>The id, version and file of a package's path.</summary>
    public static (string Id, string Version, string File) Split(string path)
    {
        var parts = path[Scheme.Length..].Split('/', 3);
        return (parts[0], parts[1], parts.Length > 2 ? parts[2] : "");
    }

    /// <summary>
    /// A path written in a file of a package, from that file's folder. Null if it leads out of the package.
    /// </summary>
    public static string? Combine(string folder, string path)
    {
        var (id, version, within) = Split(folder.Replace('\\', '/'));
        if (System.IO.Path.IsPathRooted(path)) return null;
        var parts = within.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var part in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part != "..") parts.Add(part);
            else if (parts.Count == 0) return null;
            else parts.RemoveAt(parts.Count - 1);
        }

        return Of(id, version, string.Join('/', parts));
    }
}
