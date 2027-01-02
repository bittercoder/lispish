namespace Lispish.LanguageServer;

// What strict mode asks of a file: that results are declared or can be worked out, and that nothing of unknown type is given
// to a typed parameter. Nothing here is said of a file that is not strict.
internal sealed partial class Server
{
    private bool _allStrict;

    // Set while what is judged is code that nobody finished or wrote, of which strict mode asks nothing.
    private bool _asksNothingMore;

    // Until what this returns is disposed.
    private Asking AskingNothingMore()
    {
        var asking = new Asking(this, _asksNothingMore);
        _asksNothingMore = true;
        return asking;
    }

    private readonly struct Asking(Server server, bool before) : IDisposable
    {
        public void Dispose() => server._asksNothingMore = before;
    }

    /// <summary>Has every text that is checked held to strict mode, whatever it says.</summary>
    public Server AsStrict()
    {
        _allStrict = true;
        return this;
    }

    private readonly Dictionary<string, (DateTime Written, bool? Strict)> _strictProjects = [];

    // The file's own (language ...) comes before its project's or its library's setting, which
    // comes before the default.
    private bool IsStrict(FileInfo file, string text, SourceLists lists)
    {
        if (_asksNothingMore) return false;
        if (_allStrict) return true;
        bool? own;
        try
        {
            own = LanguageClause.StrictIn(lists.Forms);
        }
        catch (ParseException)
        {
            own = null;
        }

        return own ?? ProjectStrict(file) ?? LibraryStrict(file) ?? LanguageClause.DefaultTypes == "strict";
    }

    private static string? FolderOf(FileInfo file) =>
        Uri.TryCreate(file.Uri, UriKind.Absolute, out var uri) && uri.IsFile
            ? Path.GetDirectoryName(uri.LocalPath)
            : null;

    private static bool? LibraryStrict(FileInfo file) =>
        FolderOf(file) is { } folder ? Library.Above(folder, "check", passOverSeveral: true)?.Strict : null;

    private bool? ProjectStrict(FileInfo file)
    {
        if (FolderOf(file) is not { } folder || Project.FindAbove(folder) is not { } project) return null;
        try
        {
            var written = File.GetLastWriteTimeUtc(project);
            if (!_strictProjects.TryGetValue(project, out var known) || known.Written != written)
                _strictProjects[project] = known = (written, Project.Read(project, needsMain: false).Strict);
            return known.Strict;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            // The project file says for itself what is wrong with it, and is not read again until it changes.
            _strictProjects[project] = (File.GetLastWriteTimeUtc(project), null);
            return null;
        }
    }
}
