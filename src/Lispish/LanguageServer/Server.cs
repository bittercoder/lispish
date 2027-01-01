using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>An error to send back to the client for a request.</summary>
internal sealed class RpcException(int code, string message) : Exception(message)
{
    public const int ServerNotInitialized = -32002;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;
    public const int RequestFailed = -32803;

    public int Code { get; } = code;
}

/// <summary>Reads requests and notifications from a client, one at a time, and answers them.</summary>
internal sealed partial class Server
{
    private readonly JsonRpc _rpc;
    private readonly Dictionary<string, Func<JsonNode?, JsonNode?>> _requests = [];
    private readonly Dictionary<string, Action<JsonNode?>> _notifications = [];
    private bool _initialized, _shutdown, _exit;

    public Server(JsonRpc rpc)
    {
        _rpc = rpc;
        _requests["initialize"] = Initialize;
        _requests["shutdown"] = _ =>
        {
            _shutdown = true;
            return null;
        };
        _notifications["exit"] = _ => _exit = true;
        _workspace.Forms = () => KnownForms;
        RegisterDocumentHandlers();
        RegisterFeatures();
        RegisterWorkspaceHandlers();
        RegisterLensHandlers();
        RegisterSettingsHandlers();
        RegisterFlowHandlers();
    }

    /// <summary>Serves a client on standard input and output.</summary>
    /// <returns>The exit code that <see cref="Run"/> gives.</returns>
    public static int Serve() => new Server(JsonRpc.OnStandardStreams()).Run();

    /// <summary>Serves the client until it says to exit or goes away.</summary>
    /// <returns>The process's exit code: 0 if the client shut the server down first, as the protocol asks.</returns>
    public int Run()
    {
        ReadBuiltLibraries();
        ExceptionDispatchInfo? broken = null;
        var incoming = new BlockingCollection<JsonNode>();
        new Thread(() =>
        {
            try
            {
                while (_rpc.Read() is { } message) incoming.Add(message);
            }
            catch (Exception e)
            {
                broken = ExceptionDispatchInfo.Capture(e);
            }

            incoming.CompleteAdding();
        }) { IsBackground = true, Name = "lispish-lsp-reader" }.Start();

        while (!_exit)
        {
            if (incoming.TryTake(out var message, _stale.Count > 0 ? Settle : Timeout.InfiniteTimeSpan)) Handle(message);
            else if (_stale.Count > 0) PublishStale();
            else break;
        }

        broken?.Throw();
        return _shutdown ? 0 : 1;
    }

    // How long nothing must arrive for before diagnostics are worked out, so that a completion that is sent with an edit
    // is not kept waiting for a check of the whole file.
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(25);

    // What is asked for once in each message is asked for again in the next.
    internal void BeginMessage()
    {
        _formsFor.Clear();
        _workspace.ForgetLibraries();
    }

    private void Handle(JsonNode message)
    {
        BeginMessage();
        var method = (string?)message["method"];
        var id = message["id"];
        if (method is null)
        {
            Answered(message); // a response to a request of the server's
            return;
        }


        if (id is null)
        {
            if (_notifications.TryGetValue(method, out var notify) && (_initialized || method == "exit"))
            {
                try
                {
                    notify(message["params"]);
                }
                catch (Exception e)
                {
                    Log($"{method} failed: {e}");
                }
            }

            return;
        }

        try
        {
            if (!_initialized && method != "initialize")
                throw new RpcException(RpcException.ServerNotInitialized, "The server has not been initialized");
            if (!_requests.TryGetValue(method, out var handler))
                throw new RpcException(RpcException.MethodNotFound, $"Unknown method {method}");
            Respond(id, handler(message["params"]));
        }
        catch (RpcException e)
        {
            Fail(id, e.Code, e.Message);
        }
        catch (Exception e)
        {
            Log($"{method} failed: {e}");
            Fail(id, RpcException.InternalError, e.Message);
        }
    }

    private JsonNode? Initialize(JsonNode? parameters)
    {
        _initialized = true;
        ReadClientSettings(parameters);
        StartWorkspace(parameters);
        return new JsonObject
        {
            ["capabilities"] = Capabilities(),
            ["serverInfo"] = new JsonObject { ["name"] = "lispish", ["version"] = LispishVersion.Current }
        };
    }

    private void Respond(JsonNode id, JsonNode? result) =>
        _rpc.Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result });

    private void Fail(JsonNode id, int code, string message) => _rpc.Write(new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message }
    });

    private void Notify(string method, JsonNode parameters) =>
        _rpc.Write(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

    // Standard output carries the protocol, so anything for people to read goes to standard error.
    private static void Log(string message) => Console.Error.WriteLine(message);
}
