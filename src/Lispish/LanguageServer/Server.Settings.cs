using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>
/// The settings a user can change: whether there are inlay hints, and how severe each kind of diagnostic is. They come
/// as initializationOptions, in a workspace/didChangeConfiguration notification, or from the client when it is asked
/// for its "lispish" configuration. All three have the same shape:
/// <c>{ "inlayHints": { "enabled": true }, "diagnostics": { "severity": { "unused": "off" } } }</c>.
/// <c>{ "types": { "trustedPackages": ["id"] } }</c> names the packages whose .NET declarations are believed enough to
/// run a member while code is typed. It is the person's to give, and nothing of a project's is read for it.
/// </summary>
internal sealed partial class Server
{
    private static readonly string[] SeverityCodes = ["undefined-symbol", "wrong-arity", "wrong-keyword", "wrong-type", "may-be-nil", "nil-lookup", "other-case", "argument-rule", "not-pure", "dosync-effect", "unknown-type", "unknown-member", "declarations-differ", "unused", "unawaited-task", "deprecated", "shadowed-form", "shadowed-type", "clashing-import", "type-spelling", "unknown-field", "flow", "strict", "incomplete-match", "unreachable-clause"];

    private bool _inlayHintsEnabled = true, _flowLive;
    private HashSet<string> _trustedPackages = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int> _severities = [];
    private bool _clientPullsConfiguration, _clientRefreshesHints, _clientRefreshesLenses;
    private int _nextRequest = 100;
    private readonly Dictionary<int, Action<JsonNode?>> _pending = [];

    private void ReadClientSettings(JsonNode? parameters)
    {
        _clientPullsConfiguration = (bool?)parameters?["capabilities"]?["workspace"]?["configuration"] ?? false;
        _clientRefreshesHints = (bool?)parameters?["capabilities"]?["workspace"]?["inlayHint"]?["refreshSupport"] ?? false;
        _clientRefreshesLenses = (bool?)parameters?["capabilities"]?["workspace"]?["codeLens"]?["refreshSupport"] ?? false;
        ApplySettings(parameters?["initializationOptions"]);
    }

    // Replaces the settings with those given. What is not understood is ignored, and leaves the default.
    internal void ApplySettings(JsonNode? settings)
    {
        _inlayHintsEnabled = (settings?["inlayHints"] as JsonObject)?["enabled"] is JsonValue enabled && enabled.TryGetValue<bool>(out var on) ? on : true;
        _flowLive = (settings?["flow"] as JsonObject)?["live"] is JsonValue live && live.TryGetValue<bool>(out var watching) && watching;
        _trustedPackages = new(
            (settings?["types"] as JsonObject)?["trustedPackages"] is JsonArray trusted
                ? trusted.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var id) ? id : null).OfType<string>()
                : [],
            StringComparer.OrdinalIgnoreCase);
        _severities = [];
        if ((settings?["diagnostics"] as JsonObject)?["severity"] is not JsonObject levels) return;
        foreach (var code in SeverityCodes)
            if (levels[code] is JsonValue value && value.TryGetValue<string>(out var level)
                && level switch { "error" => 1, "warning" => 2, "information" => 3, "hint" => 4, "off" => 0, _ => -1 } is var found and >= 0)
                _severities[code] = found;
    }

    // The severity to report a diagnostic with, or 0 for none.
    private int SeverityOf(string code, int normal) => _severities.GetValueOrDefault(code, normal);

    private void RegisterSettingsHandlers()
    {
        _notifications["workspace/didChangeConfiguration"] = parameters =>
        {
            if (parameters?["settings"]?["lispish"] is { } settings) Reconfigure(settings);
            else PullConfiguration();
        };
    }

    // Asks the client for its "lispish" configuration, if it can be asked.
    private void PullConfiguration()
    {
        if (!_clientPullsConfiguration) return;
        Ask("workspace/configuration",
            new JsonObject { ["items"] = new JsonArray(new JsonObject { ["section"] = "lispish" }) },
            result => Reconfigure(result is JsonArray { Count: > 0 } sections ? sections[0] : null));
    }

    private void Reconfigure(JsonNode? settings)
    {
        var (hints, live) = (_inlayHintsEnabled, _flowLive);
        ApplySettings(settings);
        RepublishAll();
        if (live != _flowLive && _clientRefreshesLenses) Ask("workspace/codeLens/refresh", null, _ => { });
        if (hints != _inlayHintsEnabled && _clientRefreshesHints) Ask("workspace/inlayHint/refresh", null, _ => { });
    }

    // Sends a request to the client; its answer is given to the handler.
    private void Ask(string method, JsonNode? parameters, Action<JsonNode?> answered)
    {
        var id = _nextRequest++;
        _pending[id] = answered;
        _rpc.Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
    }

    // The client's answer to a request of the server's, which is ignored if it is not one that is waited for.
    private void Answered(JsonNode message)
    {
        if (message["id"] is not JsonValue idValue || !idValue.TryGetValue<int>(out var id) || !_pending.Remove(id, out var answered)) return;
        // A failed or empty answer says nothing about the settings, so they stay as they are.
        if (message["error"] is not null || message["result"] is null) return;
        try
        {
            answered(message["result"]);
        }
        catch (Exception e)
        {
            Log($"answer to request {id} failed: {e}");
        }
    }
}
