using System.Runtime.CompilerServices;
using System.Collections.Concurrent;
namespace Lispish.LanguageServer;

/// <summary>One name a require brings in with :refer, as it is written in the module and as the requirer calls it.</summary>
internal sealed record Referred(string Name, string Local);

/// <summary>
/// A require: what it asks for and the names it brings in. A <c>(load "path")</c> is kept as one with nothing named
/// and IsLoad set: it evaluates a file that is not a module, whose definitions all become global.
/// </summary>
internal sealed record RequireInfo(string Target, bool ByName, string? Alias, IReadOnlyList<Referred> Refer, bool IsLoad = false);

/// <summary>What the workspace knows of one file: its text, whether a client has it open, and what it defines and requires.</summary>
internal sealed record FileInfo(string Uri, string Text, bool IsOpen, string? ModuleName,
    IReadOnlyList<Definition> Definitions, IReadOnlyList<RequireInfo> Requires)
{
    /// <summary>The names that other files can use: a module's export list, or every definition of a file with none.</summary>
    public IEnumerable<string> Exports
    {
        get
        {
            if (ModuleName is null) return Definitions.Where(d => d.SymbolKind != 6).Select(d => d.Name).Distinct();
            return ExportList;
        }
    }

    public IReadOnlyList<string> ExportList { get; init; } = [];

    // Keyed by the list, so that a copy with other definitions does not answer from these.
    private static readonly ConditionalWeakTable<IReadOnlyList<Definition>, ILookup<string, Definition>> ByName = [];

    /// <summary>The definitions by a name, in the order written.</summary>
    public IEnumerable<Definition> Named(string name) =>
        ByName.GetValue(Definitions, static all => all.ToLookup(d => d.Name, StringComparer.Ordinal))[name];

    /// <summary>
    /// Whether a form that does not parse may have given names, exports or requires that cannot be read from it.
    /// </summary>
    public bool Lossy { get; init; }

    /// <summary>
    /// Whether it is a module that ships in the assembly, such as lispish.frames. It is read for what it exports, and
    /// there is no file of it to go to or to change.
    /// </summary>
    public bool IsBuiltIn { get; init; }

    /// <summary>Whether it is a file inside a package, or a copy of one, which is not the user's to change.</summary>
    public bool IsPackaged => PackagePath.Is(Uri);

    /// <summary>Whether the file has a <c>package</c> form, which may give a module to any file that runs after.</summary>
    public bool HasPackageForm { get; init; }

    /// <summary>Whether the file has a <c>load</c> that is not followed: not a literal path, or not where it runs in the file's own scope.</summary>
    public bool UnfollowedLoad { get; init; }

    private IReadOnlyList<string>? _hostCalls;

    /// <summary>The forms of the lispish-web host that the file calls, one of which it may have defined itself.</summary>
    public IReadOnlyList<string> HostCalls => _hostCalls ??= WebHost.CalledIn(Text);

    /// <summary>Whether the file requires or loads web.lsp.</summary>
    public bool RequiresWebHost =>
        Requires.Any(r => r.Target == "web.lsp" || r.Target.EndsWith("/web.lsp", StringComparison.Ordinal));

    private bool? _declaresWebHost;

    /// <summary>
    /// Whether the file says that the program is a web one: it requires or loads web.lsp, or has a defendpoints. web.lsp
    /// itself does, which defines the host's forms rather than calling them.
    /// </summary>
    public bool DeclaresWebHost =>
        _declaresWebHost ??= RequiresWebHost || Text.Contains("(defendpoints", StringComparison.Ordinal);

    /// <summary>
    /// Whether the file uses the lispish-web host: it requires or loads web.lsp, or calls a form of the host that is not
    /// among the names that the program defines.
    /// </summary>
    public bool UsesWebHost(IReadOnlySet<string> defined) =>
        RequiresWebHost || HostCalls.Any(call => !defined.Contains(call));

    private bool? _definesMacro;

    /// <summary>What the file marks with <c>deprecate</c>, by name.</summary>
    public IReadOnlyDictionary<string, Deprecation> Deprecations { get; init; } =
        System.Collections.Frozen.FrozenDictionary<string, Deprecation>.Empty;

    /// <summary>Whether the file defines a macro with <c>defmacro</c>.</summary>
    public bool DefinesMacro => _definesMacro ??= Definitions.Any(d => d.Form == "defmacro");
}

/// <summary>
/// The *.lsp files of the workspace folders and the documents that are open, with an index of what each defines and
/// requires. Text that a client has open is used in place of what is on disk.
/// </summary>
internal sealed class Workspace
{
    private readonly Dictionary<string, FileInfo> _files = [];
    private readonly List<string> _roots = [];

    /// <summary>The user's files. A copy of a package's file that is open is not one.</summary>
    public IEnumerable<FileInfo> Files => _files.Values.Where(f => !f.IsPackaged);

    public IReadOnlyList<string> Roots => _roots;

    /// <summary>What finds what the packages give a folder.</summary>
    public Func<string, ProjectLibraries?> LibrariesFor { get; set; } = ProjectLibraries.OfFolder;

    // Asked for once for each folder while a message is handled, as finding them looks at the disk.
    private readonly Dictionary<string, ProjectLibraries?> _libraries = [];

    // What the projects seen so far see of each version of each package, for what a file of one requires.
    private readonly Dictionary<(string Id, string Version), PackageScope> _scopes = [];

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Text, FileInfo? Info)>
        PackagedFiles = new();

    /// <summary>Has the packages looked for again, as restoring or a change to a project may have changed them.</summary>
    public void ForgetLibraries() => _libraries.Clear();

    private ProjectLibraries? LibrariesIn(string folder)
    {
        if (_libraries.TryGetValue(folder, out var known)) return known;
        var found = _libraries[folder] = LibrariesFor(folder);
        foreach (var library in found?.Scope.All ?? []) _scopes[(library.Id, library.Version)] = found!.Scope;
        return found;
    }

    /// <summary>What the packages give the file at a URI, if it is in a project.</summary>
    public ProjectLibraries? LibrariesOf(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile
            ? LibrariesIn(System.IO.Path.GetDirectoryName(parsed.LocalPath)!)
            : null;

    // The open text of a copy stands for the file, as it does for any file.
    private FileInfo? Packaged(string path)
    {
        if (_files.TryGetValue(path, out var open)) return open;
        if (PackagePath.Read(path) is not { } text) return null;
        if (!PackagedFiles.TryGetValue(path, out var known) || known.Text != text)
            PackagedFiles[path] = known = (text, Index(path, text, open: false));
        return known.Info;
    }

    // As require does it: a file of a package sees that package and what it depends on, and never a file on disk.
    private FileInfo? ResolvePackaged(FileInfo from, RequireInfo require)
    {
        var folder = from.Uri[..from.Uri.LastIndexOf('/')];
        if (!require.ByName)
            return PackagePath.Combine(folder, require.Target) is { } file ? Packaged(file) : null;
        var (id, version, _) = PackagePath.Split(from.Uri);
        // A copy may be opened before any file of a project has been asked about.
        if (!_scopes.ContainsKey((id, version)))
            foreach (var root in _roots) LibrariesIn(new Uri(root).LocalPath);
        return _scopes.GetValueOrDefault((id, version))?.Resolve(ModuleNames.OfFile(require.Target), from.Uri)
            is { } found
            ? Packaged(found)
            : null;
    }

    /// <summary>The forms there are, by which what a file defines is found.</summary>
    public Func<FormRegistry> Forms { get; set; } = () => Evaluator.CoreForms;

    /// <summary>The form of a URI that files are known by, so that two writings of one place are the same.</summary>
    public static string Canonical(string uri)
    {
        try
        {
            var parsed = new Uri(uri);
            // A copy of a package's file is known by the file's own name, so that it is taken for what it is.
            return parsed.IsFile && PackagePath.OfCopy(parsed.LocalPath) is { } packaged ? packaged : parsed.AbsoluteUri;
        }
        catch (UriFormatException)
        {
            return uri;
        }
    }

    public FileInfo? Find(string uri) => _files.GetValueOrDefault(Canonical(uri));

    // ---- keeping the index

    public void AddFolder(string uri)
    {
        var root = Canonical(uri).TrimEnd('/');
        if (_roots.Contains(root)) return;
        _roots.Add(root);
        if (!Uri.TryCreate(root, UriKind.Absolute, out var parsed) || !parsed.IsFile || !Directory.Exists(parsed.LocalPath)) return;
        foreach (var path in Scan(parsed.LocalPath).Where(ProjectFiles.IsSourceFile)) LoadFromDisk(new Uri(path).AbsoluteUri);
    }

    public void RemoveFolder(string uri)
    {
        var root = Canonical(uri).TrimEnd('/');
        if (!_roots.Remove(root)) return;
        foreach (var file in _files.Values.Where(f => !f.IsOpen && f.Uri.StartsWith(root + "/", StringComparison.Ordinal)).ToList())
            if (!_roots.Any(r => file.Uri.StartsWith(r + "/", StringComparison.Ordinal)))
                _files.Remove(file.Uri);
    }

    /// <summary>The files under a folder, passing over what cannot be read.</summary>
    /// <param name="enter">
    /// Which folders inside it to look in. By default, those that <see cref="ProjectFiles.IsSourceFolder"/> has.
    /// </param>
    /// <param name="unreadable">Told of each folder that cannot be read.</param>
    internal static IEnumerable<string> Scan(
        string folder, Func<string, bool>? enter = null, string pattern = "*.lsp",
        Action<string, Exception>? unreadable = null)
    {
        enter ??= ProjectFiles.IsSourceFolder;
        IEnumerable<string> files, folders;
        try
        {
            files = Directory.GetFiles(folder, pattern);
            folders = Directory.GetDirectories(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            unreadable?.Invoke(folder, e);
            yield break;
        }

        foreach (var file in files) yield return file;
        foreach (var sub in folders.Where(enter))
            foreach (var file in Scan(sub, enter, pattern, unreadable))
                yield return file;
    }

    // Whether a file is in a folder of the workspace without being part of it, as a published copy is.
    private bool IsLeftOut(string key)
    {
        if (_roots.FirstOrDefault(r => key.StartsWith(r + "/", StringComparison.Ordinal)) is not { } root
            || !Uri.TryCreate(key, UriKind.Absolute, out var file) || !file.IsFile)
            return false;
        var top = new Uri(root).LocalPath;
        if (!ProjectFiles.IsSourceFile(file.LocalPath)) return true;
        for (var folder = System.IO.Path.GetDirectoryName(file.LocalPath);
             folder is not null && folder.Length > top.Length;
             folder = System.IO.Path.GetDirectoryName(folder))
            if (!ProjectFiles.IsSourceFolder(folder)) return true;
        return false;
    }

    /// <summary>The names that any of these files defines.</summary>
    public static IReadOnlySet<string> Defined(IEnumerable<FileInfo> files) =>
        files.SelectMany(f => f.Definitions).Select(d => d.Name).ToHashSet();

    /// <summary>
    /// Whether the files, taken as one program, use the lispish-web host: one requires web.lsp, or calls a form of the
    /// host that none of them defines.
    /// </summary>
    public static bool UsesWebHost(IEnumerable<string> paths)
    {
        var files = paths.Select(p => Index(new Uri(p).AbsoluteUri, File.ReadAllText(p), open: false))
            .OfType<FileInfo>().ToList();
        var defined = Defined(files);
        return files.Any(f => f.UsesWebHost(defined));
    }

    /// <summary>
    /// Indexes a file and what it requires and loads, and what those do, looking where running it would. It is for a
    /// file on its own, whose folder may hold anything.
    /// </summary>
    public IReadOnlyList<string> Reach(string path)
    {
        var reached = new System.Collections.Generic.List<string>();
        var waiting = new Queue<string>([System.IO.Path.GetFullPath(path)]);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (waiting.TryDequeue(out var next))
        {
            var key = new Uri(next).AbsoluteUri;
            if (!seen.Add(key) || !LoadFromDisk(key)) continue;
            reached.Add(next);
            var folder = System.IO.Path.GetDirectoryName(next)!;
            foreach (var require in _files[key].Requires)
                if (Evaluator.FindFile(require.Target, require.ByName, folder) is { } found)
                    waiting.Enqueue(found);
        }

        return reached;
    }

    public void SetOpen(string uri, string text) => Set(Canonical(uri), text, open: true);

    /// <summary>Has a file hold other text until what is returned is disposed.</summary>
    public IDisposable Lend(string uri, string text)
    {
        var key = Canonical(uri);
        var before = _files.GetValueOrDefault(key);
        Set(key, text, open: true);
        return new Returned(() =>
        {
            if (before is null) _files.Remove(key);
            else _files[key] = before;
        });
    }

    private sealed class Returned(Action back) : IDisposable
    {
        public void Dispose() => back();
    }

    /// <summary>A client closed a document: what is on disk is the file again, or nothing if it is not there.</summary>
    public void Close(string uri)
    {
        var key = Canonical(uri);
        if (!LoadFromDisk(key) || !InWorkspace(key) || IsLeftOut(key)) _files.Remove(key);
    }

    /// <summary>A file changed on disk; open documents are not affected.</summary>
    public void DiskChanged(string uri)
    {
        var key = Canonical(uri);
        if (_files.TryGetValue(key, out var existing) && existing.IsOpen) return;
        if (existing is null && IsLeftOut(key)) return;
        if (!LoadFromDisk(key)) _files.Remove(key);
    }

    private bool InWorkspace(string key) => _roots.Any(r => key.StartsWith(r + "/", StringComparison.Ordinal));

    private bool LoadFromDisk(string key)
    {
        if (!key.EndsWith(".lsp", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(key, UriKind.Absolute, out var parsed)
            || !parsed.IsFile)
            return false;
        try
        {
            if (!File.Exists(parsed.LocalPath)) return false;
            Set(key, File.ReadAllText(parsed.LocalPath), open: false);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Set(string key, string text, bool open)
    {
        var info = Index(key, text, open, Forms());
        // While such a form is typed in an open document, what the file last said is not forgotten.
        if (info.Lossy && open && _files.TryGetValue(key, out var previous)) info = Remembering(info, previous);

        _files[key] = info;
    }

    // What can be read of a file, with what it said before that can no longer be read. Where that was written is only
    // roughly known, so it is kept within the text and marked as broken.
    private static FileInfo Remembering(FileInfo read, FileInfo previous)
    {
        var names = read.Definitions.Select(d => d.Name).ToHashSet();
        int Within(int at) => Math.Min(at, read.Text.Length);
        var lost = previous.Definitions.Where(d => !names.Contains(d.Name)).Select(d => d with
        {
            Start = Within(d.Start), End = Within(d.End), NameStart = Within(d.NameStart), NameEnd = Within(d.NameEnd), Broken = true
        });
        return read with
        {
            ModuleName = read.ModuleName ?? previous.ModuleName,
            Definitions = [.. read.Definitions, .. lost],
            Requires = [.. read.Requires, .. previous.Requires.Where(p => read.Requires.All(r => r.Target != p.Target || r.Alias != p.Alias))],
            ExportList = read.ExportList.Count > 0 ? read.ExportList : previous.ExportList,
            HasPackageForm = read.HasPackageForm || previous.HasPackageForm,
            UnfollowedLoad = read.UnfollowedLoad || previous.UnfollowedLoad
        };
    }

    private static FileInfo Index(string uri, string text, bool open, FormRegistry? known = null)
    {
        var half = HalfWritten.Of(text);
        var forms = half.Parsed;

        string? module = null;
        var exports = new List<string>();
        var requires = new List<RequireInfo>();
        for (var i = 0; i < forms.Count; i++)
        {
            if (forms[i] is not List { Count: >= 2, First: Symbol { Package: null } head } list) continue;
            if (Evaluator.Is(head, "module") && i == 0 && list[1] is Symbol { Package: null } name)
            {
                module = name.Name;
                if (MetaClause.Take(list, 2).Left is { Count: 3 } bare && bare[2] is List { IsEmpty: false } export)
                    exports.AddRange(export.Rest.OfType<Symbol>().Where(s => s.Package is null).Select(s => s.Name));
            }
            else CollectRequires(list, requires);
        }

        var loads = requires.Count(r => r.IsLoad);
        return new FileInfo(uri, text, open, module, Definitions.Find(text, known), requires)
        {
            ExportList = exports,
            Lossy = half.Broken.Any(n => n.Head is not { } h || !DefinitionHeads.IsDefinition(text[h.Start..h.End])),
            HasPackageForm = forms.Any(f => f is List { IsEmpty: false } form && Evaluator.Is(form.First, "package")),
            Deprecations = Deprecation.In(forms),
            UnfollowedLoad = forms.Sum(CountLoads) > loads
        };
    }

    // Forms that run their parts in the scope they are in, so a require inside one brings its names into that scope.
    private static readonly HashSet<string> Transparent = ["do", "if", "when", "unless", "and", "or"];

    // A require is followed where the evaluator links its names into the file's own scope: at the top level, or inside
    // forms that do not make a scope. Inside a function, let and the like the names belong to that scope only.
    internal static void CollectRequires(List form, List<RequireInfo> requires)
    {
        if (form is not { IsEmpty: false, First: Symbol { Package: null } head }) return;
        if (Evaluator.Is(head, "require")) { if (ReadRequire(form) is { } require) requires.Add(require); }
        // load is a function of a path relative to the file, and what it defines is global wherever it runs; it is only
        // followed where it surely runs, and from a literal path.
        else if (Evaluator.Is(head, "load") && form is { Count: 2 } && form[1] is StringValue path)
            requires.Add(new RequireInfo(path.Value, false, null, [], IsLoad: true));
        else if (Transparent.Contains(Evaluator.Unprefixed(head.Name)))
            foreach (var part in form.Rest.OfType<List>()) CollectRequires(part, requires);
    }

    // How many forms in the tree have load at their head.
    private static int CountLoads(SExprBase form) =>
        form is List list ? (list is { IsEmpty: false } && Evaluator.Is(list.First, "load") ? 1 : 0) + list.Sum(CountLoads) : 0;

    private static RequireInfo? ReadRequire(List form)
    {
        if (form.Count < 2) return null;
        var (target, byName) = form[1] switch
        {
            Symbol { Package: null } named => (ModuleNames.ToFile(named.Name), true),
            StringValue text => (text.Value, false),
            _ => (null, false)
        };
        if (target is null) return null;

        string? alias = null;
        var refer = new List<Referred>();
        var rename = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 2; i + 1 < form.Count; i += 2)
        {
            switch (form[i], form[i + 1])
            {
                case (KeywordValue { Name: "as" }, Symbol { Package: null } a):
                    alias = a.Name;
                    break;
                // [a b] is refused where the form is checked, and read here so that the names are not reported as well.
                case (KeywordValue { Name: "refer" }, List or VectorValue):
                    var names = form[i + 1] is VectorValue vector ? BindingList.Items(vector)! : (IEnumerable<SExprBase>)(List)form[i + 1];
                    refer.AddRange(names.OfType<Symbol>().Select(n => new Referred(n.Name, n.Name)));
                    break;
                case (KeywordValue { Name: "rename" }, List pairs):
                    foreach (var pair in pairs.OfType<List>().Where(p => p is { Count: 2 } && p[0] is Symbol && p[1] is Symbol))
                        rename[((Symbol)pair[0]).Name] = ((Symbol)pair[1]).Name;
                    break;
            }
        }

        return new RequireInfo(target, byName, alias,
            [.. refer.Select(r => rename.TryGetValue(r.Name, out var other) ? r with { Local = other } : r)]);
    }

    // ---- finding files

    /// <summary>The file that a require in a file asks for: the path beside it, or for a name, in each folder above it, or the module of that name.</summary>
    public FileInfo? Resolve(FileInfo from, RequireInfo require)
    {
        // A name that starts lispish. is a module that ships with the language, whatever files there are.
        if (require.ByName && ModuleNames.OfFile(require.Target) is var named && Libraries.IsReserved(named)) return BuiltIn(named);

        if (from.IsPackaged) return ResolvePackaged(from, require);

        var folder = from.Uri[..(from.Uri.LastIndexOf('/') + 1)];
        while (folder.Length > 0)
        {
            if (Candidate(folder, require.Target) is { } candidate && _files.TryGetValue(candidate, out var found))
                return found;
            if (!require.ByName) break;
            var parent = folder.TrimEnd('/');
            var cut = parent.LastIndexOf('/');
            if (cut < 0 || folder.EndsWith("://", StringComparison.Ordinal) || cut <= parent.IndexOf("://", StringComparison.Ordinal) + 2) break;
            folder = parent[..(cut + 1)];
        }

        if (!require.ByName) return null;
        // A package's module comes before a file elsewhere that declares the name, which running would not find.
        var module = ModuleNames.OfFile(require.Target);
        return LibrariesOf(from.Uri)?.Scope.Resolve(module, null) is { } packaged
            ? Packaged(packaged)
            : Files.FirstOrDefault(f => f.ModuleName == module);
    }

    private static readonly ConcurrentDictionary<string, FileInfo?> BuiltIns = new();

    internal static FileInfo? BuiltIn(string name) => BuiltIns.GetOrAdd(name, static name =>
        Libraries.PathOf(name) is { } path
            ? Index(EmbeddedSources.IdOf(path), Libraries.Read(path), open: false) is { } info ? info with { IsBuiltIn = true } : null
            : null);

    // The URI that a require path leads to from a folder, which depends on nothing but the two strings. Every call of a
    // name from elsewhere asks for one.
    private readonly ConcurrentDictionary<(string Folder, string Target), string?> _candidates = [];

    private string? Candidate(string folder, string target)
    {
        if (_candidates.TryGetValue((folder, target), out var found)) return found;
        // A path that is still being typed leaves one for each keystroke.
        if (_candidates.Count >= 1000) _candidates.Clear();
        return _candidates.GetOrAdd((folder, target), static asked =>
            Uri.TryCreate(new Uri(asked.Folder), EscapePath(asked.Target), out var uri) ? uri.AbsoluteUri : null);
    }

    /// <summary>A path as part of a URI: escaped, but for the characters that have a meaning in one.</summary>
    private static string EscapePath(string path) =>
        ":/?#[]@!$&'()*+,;=".Aggregate(Uri.EscapeDataString(path), (escaped, c) => escaped.Replace(Uri.HexEscape(c), c.ToString()));

    /// <summary>Every file that requires a file, with the require.</summary>
    public IEnumerable<(FileInfo File, RequireInfo Require)> Importers(FileInfo target) =>
        _files.Values.SelectMany(f => f.Requires.Select(r => (File: f, Require: r)))
            .Where(x => x.File != target && Resolve(x.File, x.Require)?.Uri == target.Uri);

    /// <summary>Every file that loads a file.</summary>
    public IEnumerable<FileInfo> Loaders(FileInfo target) =>
        _files.Values.Where(f => f != target && f.Requires.Any(r => r.IsLoad && Resolve(f, r)?.Uri == target.Uri));

    /// <summary>The definitions of the workspace whose names contain the query's letters in order, ignoring case.</summary>
    public IEnumerable<(FileInfo File, Definition Definition)> Symbols(string query) =>
        Files.OrderBy(f => f.Uri, StringComparer.Ordinal)
            .SelectMany(f => f.Definitions.Select(d => (File: f, Definition: d)))
            .Where(x => IsSubsequence(query, x.Definition.Name));

    private static bool IsSubsequence(string query, string name)
    {
        var at = 0;
        foreach (var c in name)
            if (at < query.Length && char.ToLowerInvariant(c) == char.ToLowerInvariant(query[at])) at++;
        return at == query.Length;
    }
}
