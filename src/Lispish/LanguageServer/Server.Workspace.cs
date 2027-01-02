using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>Workspace folders, the files in them, and the requests across them.</summary>
internal sealed partial class Server
{
    private readonly Workspace _workspace = new();
    private bool _clientWatchesFiles;
    private readonly EditorLibraries _editorLibraries = new();
    private CrossFile? _crossFileCache;
    private CrossFile _crossFile => _crossFileCache ??= new CrossFile(_workspace);

    // The URI a client used for an open document, which may be written differently from the canonical one.
    private readonly Dictionary<string, string> _clientUris = [];

    // A file of a package is written to disk when an editor is told of it.
    private string DisplayUri(string canonical) =>
        _clientUris.TryGetValue(canonical, out var used) ? used
        : PackagePath.Is(canonical) ? new Uri(PackagePath.Materialize(canonical)).AbsoluteUri
        : canonical;

    // Where the global name at an offset of an open document comes from, if it is defined in or imported from a file of the workspace.
    private Origin? OriginAt(string uri, int offset)
    {
        if (_workspace.Find(uri) is not { } file) return null;
        var resolver = EditingResolverOf(uri, file.Text);
        if (resolver?.Resolve(offset) is { } resolution)
        {
            if (resolution.IsLocal) return null;
            if (_crossFile.OriginOf(file, resolution.Name, offset) is { } origin) return origin;
            if (OriginInLoader(file, [.. SharingLoaders(file)], resolution.Name) is { } loaders) return loaders;
            var written = resolution.Occurrences.FirstOrDefault(o => o.Range.Start <= offset && offset <= o.Range.End);
            return written is not null && resolver.ExtendedProtocol(written.Range.Start) is { } protocol
                ? _crossFile.ProtocolMethod(file, protocol, resolution.Name)
                : null;
        }
        // In a form that does not parse, the name is what is written there, unless the form binds it.
        if (!HalfWritten.Of(file.Text).IsBrokenAt(offset)
            || new TextIndex(file.Text).TokenAt(offset) is not var (start, end))
            return null;
        var name = file.Text[start..end];
        return CompletionScope.Locals(file.Text, Syntax.Of(file.Text), offset, start, FormsFor(uri)).Any(l => l.Name == name)
            ? null
            : _crossFile.OriginOf(file, name, offset);
    }

    // As OriginAt, but a name imported under :rename is its own origin in the file that renamed it.
    private Origin? NameOriginAt(string uri, int offset)
    {
        if (_workspace.Find(uri) is { } file && ResolverOf(uri, file.Text)?.Resolve(offset) is { IsLocal: false } resolution
            && _crossFile.LocalNameOf(file, resolution.Name) is { } local)
            return local;
        // A built-in module's names are not followed into it.
        return OriginAt(uri, offset) is { File.IsBuiltIn: false } origin ? origin : null;
    }

    private void RegisterWorkspaceHandlers()
    {
        _requests["workspace/symbol"] = WorkspaceSymbol;
        _notifications["initialized"] = _ =>
        {
            RegisterFileWatching();
            PullConfiguration();
        };
        _notifications["workspace/didChangeWatchedFiles"] = parameters =>
        {
            var changed = parameters!["changes"]!.AsArray().Select(change => (string)change!["uri"]!).ToList();
            foreach (var uri in changed) _workspace.DiskChanged(uri);
            if (changed.Any(IsReadForLibraries)) _editorLibraries.Forget();
            // A build of a library may have changed which names its C# adds, and its .csproj says how types are judged.
            if (changed.Any(uri => (uri.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                                    || uri.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                                   && Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
                                   && _editorLibraries.IsOfALibrary(parsed.LocalPath)))
                RepublishAll();
        };
        _notifications["workspace/didChangeWorkspaceFolders"] = parameters =>
        {
            var change = parameters!["event"]!;
            foreach (var removed in change["removed"]?.AsArray() ?? []) _workspace.RemoveFolder((string)removed!["uri"]!);
            foreach (var added in change["added"]?.AsArray() ?? []) _workspace.AddFolder((string)added!["uri"]!);
        };
    }

    // For an editor, which reads a library's last build. lispish check builds the library instead.
    public void ReadBuiltLibraries() => _workspace.LibrariesFor = _editorLibraries.Of;

    private static readonly string[] ReadForLibraries =
        ["**/bin/**/*.dll", "**/*.csproj", "**/*.props", "**/*.targets", "**/project.assets.json"];

    private static bool IsReadForLibraries(string uri) =>
        new[] { ".dll", ".csproj", ".props", ".targets", "/project.assets.json", "/project.lsp" }
            .Any(end => uri.EndsWith(end, StringComparison.OrdinalIgnoreCase));

    private void StartWorkspace(JsonNode? parameters)
    {
        _clientWatchesFiles = (bool?)parameters?["capabilities"]?["workspace"]?["didChangeWatchedFiles"]?["dynamicRegistration"] ?? false;
        if (parameters?["workspaceFolders"] is JsonArray folders)
            foreach (var folder in folders) _workspace.AddFolder((string)folder!["uri"]!);
        else if ((string?)parameters?["rootUri"] is { } root)
            _workspace.AddFolder(root);
    }

    private void RegisterFileWatching()
    {
        if (!_clientWatchesFiles) return;
        _rpc.Write(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "client/registerCapability",
            ["params"] = new JsonObject
            {
                ["registrations"] = new JsonArray(new JsonObject
                {
                    ["id"] = 1,
                    ["method"] = "workspace/didChangeWatchedFiles",
                    ["registerOptions"] = new JsonObject
                    {
                        ["watchers"] = new JsonArray([.. ReadForLibraries.Prepend("**/*.lsp")
                            .Select(glob => new JsonObject { ["globPattern"] = glob })])
                    }
                })
            }
        });
    }

    private void RepublishAll()
    {
        foreach (var (uri, text) in _documents.ToList()) PublishDiagnostics(uri, Diagnose(uri, text));
    }

    private JsonNode? WorkspaceSymbol(JsonNode? parameters)
    {
        var result = new JsonArray();
        foreach (var (file, d) in _workspace.Symbols((string?)parameters?["query"] ?? ""))
        {
            var index = new TextIndex(file.Text);
            result.Add(new JsonObject
            {
                ["name"] = d.Name,
                ["kind"] = d.SymbolKind,
                ["containerName"] = file.ModuleName,
                ["location"] = new JsonObject { ["uri"] = file.Uri, ["range"] = index.Range(d.NameStart, d.NameEnd) }
            });
        }

        return result;
    }
}
