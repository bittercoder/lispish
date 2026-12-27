namespace Lispish.LanguageServer;

// What the editor knows of the packages of each folder. Unlike lispish check, which builds a library that it is asked
// about, the editor reads the last build. It is asked on every message, so answers are kept until a file they came from
// changes.
internal sealed class EditorLibraries
{
    private readonly Dictionary<string, (Stamp Read, Library? Library)> _folders = [];
    private readonly Dictionary<string, (Stamp Read, ProjectLibraries Found)> _builds = [];
    private readonly HashSet<string> _libraries = [];

    public ProjectLibraries? Of(string folder)
    {
        if (LibraryAbove(folder) is not { } library) return ProjectLibraries.OfFolder(folder);
        _libraries.Add(library.Csproj);
        if (_builds.TryGetValue(library.Csproj, out var kept) && kept.Read.IsFresh) return kept.Found;
        var read = new Stamp();
        var found = BuiltLibrary.Read(library, read);
        // What could not be read may be there next time without any file that was read having changed.
        if (found.NamesAreUnknown) _builds.Remove(library.Csproj);
        else _builds[library.Csproj] = (read, found);
        return found;
    }

    public void Forget()
    {
        _folders.Clear();
        _builds.Clear();
    }

    // Whether an assembly may be what a build of one of the libraries seen so far wrote.
    public bool IsOfALibrary(string assembly) => _libraries.Any(csproj =>
    {
        var separator = Path.DirectorySeparatorChar;
        return assembly.StartsWith(Path.GetDirectoryName(csproj) + separator, StringComparison.OrdinalIgnoreCase)
               || assembly.Contains(
                   separator + Path.Combine("artifacts", "bin", Path.GetFileNameWithoutExtension(csproj)) + separator,
                   StringComparison.OrdinalIgnoreCase);
    });

    // The library that has names to read from its build, kept for folders that have none too.
    private Library? LibraryAbove(string folder)
    {
        if (_folders.TryGetValue(folder, out var kept) && kept.Read.IsFresh) return kept.Library;
        var read = new Stamp();
        // Adding a file to a folder changes when the folder was written. Editing one does not.
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
        {
            read.Add(at);
            foreach (var csproj in Library.ProjectsIn(at)) read.Add(csproj);
            if (Project.Find(at) is not null || Path.Exists(Path.Combine(at, ".git"))) break;
        }

        var library = Library.Above(folder, "lsp", passOverSeveral: true);
        if (library is not null)
            foreach (var file in library.ReadBy()) read.Add(file);
        if (library is { HasReferences: false }) library = null;
        _folders[folder] = (read, library);
        return library;
    }
}
