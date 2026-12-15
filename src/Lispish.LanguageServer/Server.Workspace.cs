using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>Workspace folders, the files in them, and the requests across them.</summary>
internal sealed partial class Server
{
    private readonly Workspace _workspace = new();
    private bool _clientWatchesFiles;

    private void RegisterWorkspaceHandlers()
    {
        _requests["workspace/symbol"] = WorkspaceSymbol;
        _notifications["initialized"] = _ => RegisterFileWatching();
        _notifications["workspace/didChangeWatchedFiles"] = parameters =>
        {
            foreach (var change in parameters!["changes"]!.AsArray())
                _workspace.DiskChanged((string)change!["uri"]!);
        };
        _notifications["workspace/didChangeWorkspaceFolders"] = parameters =>
        {
            var change = parameters!["event"]!;
            foreach (var removed in change["removed"]?.AsArray() ?? []) _workspace.RemoveFolder((string)removed!["uri"]!);
            foreach (var added in change["added"]?.AsArray() ?? []) _workspace.AddFolder((string)added!["uri"]!);
        };
    }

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
                        ["watchers"] = new JsonArray(new JsonObject { ["globPattern"] = "**/*.lsp" })
                    }
                })
            }
        });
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
