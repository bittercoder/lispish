using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Lispish;

/// <summary>
/// The names of the files that are inside packages, such as <c>package:Acme.Strings/1.0.0/acme/strings.lsp</c>. Errors
/// show the name, and require and load read the text from the <see cref="PackageLibrary"/>. A copy is written to disk
/// only where an editor is to open one.
/// </summary>
internal static class PackagePath
{
    public const string Scheme = "package:";

    // Where each package has been copied to, under each cache.
    private static readonly ConcurrentDictionary<(string Sources, PackageLibrary Library), string> Copies = new();

    public static bool Is(string? path) => path is not null && path.StartsWith(Scheme, StringComparison.Ordinal);

    public static string Of(string id, string version, string file) => $"{Scheme}{id}/{version}/{file}";

    public static string? Read(string path)
    {
        var (id, version, file) = Split(path);
        return PackageLibrary.Find(id, version)?.Files.GetValueOrDefault(file);
    }

    /// <summary>The id, version and file of a package's path.</summary>
    public static (string Id, string Version, string File) Split(string path)
    {
        var parts = path[Scheme.Length..].Split('/', 3);
        return (parts[0], parts.Length > 1 ? parts[1] : "", parts.Length > 2 ? parts[2] : "");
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

    private static string Sources => System.IO.Path.Combine(Packages.Cache(), "sources");

    /// <summary>
    /// The file of a package as a file on disk, for an editor to open. The whole package is written, so that what one
    /// file requires is beside it, into a folder named by all that is in it.
    /// </summary>
    public static string Materialize(string path)
    {
        var (id, version, file) = Split(path);
        var library = PackageLibrary.Find(id, version)!;
        var folder = Copies.GetOrAdd((Sources, library), static key => System.IO.Path.Combine(
            key.Sources, Hash(key.Library), key.Library.Id, key.Library.Version));
        foreach (var (name, text) in library.Files)
            Write(System.IO.Path.GetFullPath(name, folder), Encoding.UTF8.GetBytes(text));
        return System.IO.Path.GetFullPath(file, folder);
    }

    /// <summary>
    /// Writes a file of a cache, beside it and then renamed, so that no one reads part of it. One that is not of the
    /// right length is written again.
    /// </summary>
    public static void Write(string target, byte[] bytes)
    {
        if (IsWhole()) return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        var beside = $"{target}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(beside, bytes);
        try
        {
            File.Move(beside, target, overwrite: true);
        }
        // Windows does not replace a file that is being read, which another may have just written.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && IsWhole())
        {
            File.Delete(beside);
        }

        bool IsWhole() => new FileInfo(target) is { Exists: true } found && found.Length == bytes.Length;
    }

    /// <summary>The package's path that a file on disk is a copy of, or null if it is not a copy.</summary>
    public static string? OfCopy(string file)
    {
        var sources = Sources + System.IO.Path.DirectorySeparatorChar;
        if (!file.StartsWith(sources, StringComparison.OrdinalIgnoreCase)) return null;
        // A folder named by what is in it, the id, the version, and then the file.
        var parts = file[sources.Length..].Split(System.IO.Path.DirectorySeparatorChar, 4);
        return parts.Length == 4 ? Of(parts[1], parts[2], parts[3].Replace('\\', '/')) : null;
    }

    private static string Hash(PackageLibrary library) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Concat(library.Files.Select(f => $"{f.Key}\n{f.Value.Length}\n{f.Value}")))))[..16];
}
