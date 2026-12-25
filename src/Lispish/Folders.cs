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
    /// done. Windows refuses to move a folder whose files are in use, and says only that access is denied.
    /// </summary>
    public static void Replace(string folder, string made, string old)
    {
        if (Directory.Exists(folder)) Directory.Move(folder, old);
        Directory.Move(made, folder);
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
    }
}
