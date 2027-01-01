using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

/// <summary>A language client for tests, talking to a server running on another thread.</summary>
internal sealed class TestClient : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly QueueStream _toServer = new();
    private readonly QueueStream _fromServer = new();
    private readonly JsonRpc _client;
    private readonly BlockingCollection<JsonNode> _incoming = [];
    private readonly List<JsonNode> _notifications = [];
    private readonly Thread _server;
    private int _nextId;

    /// <param name="make">What makes the server's evaluator, which a host that adds forms of its own gives.</param>
    public TestClient(Func<Evaluator>? make = null)
    {
        _client = new JsonRpc(_fromServer, _toServer);
        var server = Server = make is null
            ? new Server(new JsonRpc(_toServer, _fromServer))
            : new Server(new JsonRpc(_toServer, _fromServer)) { Make = make };
        _server = new Thread(() => ExitCode = server.Run()) { IsBackground = true };
        _server.Start();
        new Thread(() =>
        {
            try
            {
                while (_client.Read() is { } message) _incoming.Add(message);
            }
            finally
            {
                _incoming.CompleteAdding();
            }
        }) { IsBackground = true }.Start();
    }

    public Server Server { get; }

    public int? ExitCode { get; private set; }

    /// <summary>Sends a request and waits for its response, keeping any notifications that come first.</summary>
    public JsonNode Request(string method, JsonNode? parameters = null)
    {
        var id = ++_nextId;
        _client.Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
        while (true)
        {
            var message = Next();
            if ((int?)message["id"] == id && message["method"] is null) return message;
            _notifications.Add(message);
        }
    }

    public void Notify(string method, JsonNode? parameters = null) =>
        _client.Write(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

    /// <summary>The params of the next notification of a kind, waiting for it if it has not come.</summary>
    public JsonNode Notification(string method)
    {
        while (true)
        {
            var found = _notifications.FindIndex(n => (string?)n["method"] == method);
            if (found >= 0)
            {
                var message = _notifications[found];
                _notifications.RemoveAt(found);
                return message["params"]!;
            }

            _notifications.Add(Next());
        }
    }

    /// <summary>Whether one of a kind has come and has not been taken. A request first brings in those sent before, other than diagnostics, which wait for a quiet server.</summary>
    public bool HasNotification(string method) => _notifications.Any(n => (string?)n["method"] == method);

    /// <summary>The next request that the server sent, waiting for it if it has not come.</summary>
    public JsonNode ServerRequest(string method)
    {
        while (true)
        {
            var found = _notifications.FindIndex(n => (string?)n["method"] == method && n["id"] is not null);
            if (found >= 0)
            {
                var message = _notifications[found];
                _notifications.RemoveAt(found);
                return message;
            }

            _notifications.Add(Next());
        }
    }

    /// <summary>Answers a request that the server sent.</summary>
    public void Respond(JsonNode request, JsonNode? result) =>
        _client.Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = request["id"]!.DeepClone(), ["result"] = result });

    /// <summary>Answers a request that the server sent with an error.</summary>
    public void RespondError(JsonNode request) =>
        _client.Write(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = request["id"]!.DeepClone(),
            ["error"] = new JsonObject { ["code"] = -32603, ["message"] = "failed" }
        });

    /// <summary>Sends a response with any id, as a misbehaving client might.</summary>
    public void RespondWithId(JsonNode id, JsonNode? result) =>
        _client.Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });

    public void WaitForExit() => Assert.True(_server.Join(Timeout), "The server did not stop");

    private JsonNode Next() =>
        _incoming.TryTake(out var message, Timeout) ? message : throw new TimeoutException("No message from the server");

    public void Dispose()
    {
        _toServer.Complete();
        _fromServer.Complete();
    }

    public static JsonObject Position(int line, int character) => new() { ["line"] = line, ["character"] = character };

    public static JsonObject Uri(string uri) => new() { ["uri"] = uri };

    public void Open(string uri, string text) => Notify("textDocument/didOpen", new JsonObject
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "lispish", ["version"] = 1, ["text"] = text }
    });

    /// <summary>Initializes with a root folder and workspace folders, and optionally dynamic file watching, then says initialized.</summary>
    public void Initialize(string? rootUri, string[]? folders = null, bool watching = false)
    {
        var workspace = new JsonObject();
        if (watching)
            workspace["didChangeWatchedFiles"] = new JsonObject { ["dynamicRegistration"] = true };
        var p = new JsonObject
        {
            ["processId"] = null,
            ["rootUri"] = rootUri,
            ["capabilities"] = new JsonObject { ["workspace"] = workspace }
        };
        if (folders is not null)
            p["workspaceFolders"] = new JsonArray([.. folders.Select(f => (JsonNode)new JsonObject { ["uri"] = f, ["name"] = f })]);
        Request("initialize", p);
        Notify("initialized", new JsonObject());
    }

    /// <summary>Initializes with options, and optionally says that the client can be asked for its configuration.</summary>
    public JsonNode Initialize(JsonNode? options, bool pull = false, bool refresh = false, bool lensRefresh = false)
    {
        var workspace = new JsonObject();
        if (pull) workspace["configuration"] = true;
        if (refresh) workspace["inlayHint"] = new JsonObject { ["refreshSupport"] = true };
        if (lensRefresh) workspace["codeLens"] = new JsonObject { ["refreshSupport"] = true };
        var result = Request("initialize", new JsonObject
        {
            ["processId"] = null,
            ["initializationOptions"] = options,
            ["capabilities"] = new JsonObject { ["workspace"] = workspace }
        });
        Notify("initialized", new JsonObject());
        return result;
    }

    public void Initialize() => Request("initialize", new JsonObject { ["processId"] = null, ["capabilities"] = new JsonObject() });
}
