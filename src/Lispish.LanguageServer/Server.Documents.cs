using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // The text of each open document, by its URI.
    private readonly Dictionary<string, string> _documents = [];

    private static JsonObject Capabilities() => new()
    {
        ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1 } // 1: the whole text each time
    };

    private void RegisterDocumentHandlers()
    {
    }

    private void RegisterFeatures()
    {
    }
}
