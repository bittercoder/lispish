using System.Text;

namespace Lispish;

/// <summary>Filling a folder so that what is there is always whole, as restore and publish do.</summary>
internal static class Folders
{
    /// <summary>Copies a folder and what is in it.</summary>
    /// <param name="file">Which files to take, by name; all of them if not given.</param>
    public static void Copy(string from, string to, Func<string, bool>? file = null)
    {
        // Made as any other folder is, and not as a temporary one, which only its owner could read.
        Directory.CreateDirectory(to);
        foreach (var path in Directory.GetFiles(from))
            if (file is null || file(Path.GetFileName(path)))
                File.Copy(path, Path.Combine(to, Path.GetFileName(path)));
        foreach (var inner in Directory.GetDirectories(from))
            Copy(inner, Path.Combine(to, Path.GetFileName(inner)), file);
    }

    /// <summary>
    /// Puts a folder that has been filled in the place of another, which is kept as <paramref name="old"/> until that is
    /// done, and is put back if it cannot be. Windows refuses to move a folder whose files are in use, and says only
    /// that access is denied.
    /// </summary>
    public static void Replace(string folder, string made, string old)
    {
        var moved = Directory.Exists(folder);
        if (moved) Directory.Move(folder, old);
        try
        {
            Directory.Move(made, folder);
        }
        catch when (moved)
        {
            Directory.Move(old, folder);
            throw;
        }

        // The new folder is in place, so an old one that will not go is no failure.
        if (moved) TryDelete(old);
    }

    /// <summary>Removes a folder if it is there and can be removed.</summary>
    public static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>What was said of files in a folder, with their paths as they are from it.</summary>
    public static string FromFolder(string said, string folder) =>
        // macOS names a temporary folder both with and without /private.
        said.Replace("/private" + folder + Path.DirectorySeparatorChar, "")
            .Replace(folder + Path.DirectorySeparatorChar, "");

    /// <summary>Writes a text file again, with a byte order mark if it had one.</summary>
    public static void Rewrite(string file, string text)
    {
        var mark = File.ReadAllBytes(file).AsSpan().StartsWith(Encoding.UTF8.GetPreamble());
        File.WriteAllText(file, text, new UTF8Encoding(mark));
    }
}
