using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class SettingsTests
{
    private const string Uri = "file:///a.lsp";
    private const string Arity = "(defn f [a] a)\n(f 1 2)";
    private const string Unused = "(defn g [] (let [x 1] 2))";

    private static JsonObject Severity(string code, string level) =>
        new() { ["diagnostics"] = new JsonObject { ["severity"] = new JsonObject { [code] = level } } };

    private static JsonArray Diagnose(TestClient client, string text)
    {
        client.Open(Uri, text);
        return client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray();
    }

    private static JsonArray Hints(TestClient client)
    {
        client.Open(Uri, "(defn f [a] a)\n(f 1)");
        return client.Request("textDocument/inlayHint", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject { ["start"] = TestClient.Position(0, 0), ["end"] = TestClient.Position(2, 0) }
        })["result"]!.AsArray();
    }

    [Fact]
    public void ByDefaultAnArityMistakeIsAWarningAndHintsAreOn()
    {
        using var client = new TestClient();
        client.Initialize();
        Assert.Equal(2, (int?)Assert.Single(Diagnose(client, Arity))!["severity"]);
        Assert.NotEmpty(Hints(client));
    }

    [Fact]
    public void InitializationOptionsCanSwitchInlayHintsOff()
    {
        using var client = new TestClient();
        client.Initialize(new JsonObject { ["inlayHints"] = new JsonObject { ["enabled"] = false } });
        Assert.Empty(Hints(client));
    }

    [Theory]
    [InlineData("error", 1)]
    [InlineData("warning", 2)]
    [InlineData("information", 3)]
    [InlineData("hint", 4)]
    public void InitializationOptionsSetASeverityForACode(string level, int severity)
    {
        using var client = new TestClient();
        client.Initialize(Severity("wrong-arity", level));
        Assert.Equal(severity, (int?)Assert.Single(Diagnose(client, Arity))!["severity"]);
    }

    [Fact]
    public void ASeverityOfOffDropsThoseDiagnostics()
    {
        using var client = new TestClient();
        client.Initialize(Severity("unused", "off"));
        Assert.Empty(Diagnose(client, Unused));
    }

    [Fact]
    public void AnUnknownLevelOrCodeIsIgnored()
    {
        using var client = new TestClient();
        client.Initialize(new JsonObject { ["diagnostics"] = new JsonObject { ["severity"] = new JsonObject { ["wrong-arity"] = "loud", ["nonsense"] = "off" } } });
        Assert.Equal(2, (int?)Assert.Single(Diagnose(client, Arity))!["severity"]);
    }

    [Fact]
    public void ParseErrorsStayErrors()
    {
        using var client = new TestClient();
        client.Initialize(Severity("wrong-arity", "off"));
        Assert.Equal(1, (int?)Assert.Single(Diagnose(client, "(def x"), d => d!["code"] is null)!["severity"]);
    }

    [Fact]
    public void ChangingTheConfigurationRepublishesOpenDocuments()
    {
        using var client = new TestClient();
        client.Initialize();
        Assert.Equal(2, (int?)Assert.Single(Diagnose(client, Arity))!["severity"]);
        client.Notify("workspace/didChangeConfiguration", new JsonObject { ["settings"] = new JsonObject { ["lispish"] = Severity("wrong-arity", "error") } });
        Assert.Equal(1, (int?)Assert.Single(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray())!["severity"]);
    }

    [Fact]
    public void ChangingTheConfigurationCanSwitchInlayHintsOff()
    {
        using var client = new TestClient();
        client.Initialize();
        Assert.NotEmpty(Hints(client));
        client.Notify("workspace/didChangeConfiguration", new JsonObject
        {
            ["settings"] = new JsonObject { ["lispish"] = new JsonObject { ["inlayHints"] = new JsonObject { ["enabled"] = false } } }
        });
        Assert.Empty(Hints(client));
    }

    [Fact]
    public void AClientThatCanBeAskedIsAskedForItsConfiguration()
    {
        using var client = new TestClient();
        client.Initialize(null, pull: true);
        var request = client.ServerRequest("workspace/configuration");
        Assert.Equal("lispish", (string?)request["params"]!["items"]![0]!["section"]);
        client.Respond(request, new JsonArray(Severity("wrong-arity", "hint")));
        Assert.Equal(4, (int?)Assert.Single(Diagnose(client, Arity))!["severity"]);
    }

    private static TestClient PullingClientWithHintSeverity()
    {
        var client = new TestClient();
        client.Initialize(Severity("wrong-arity", "hint"), pull: true);
        return client;
    }

    [Fact]
    public void AnErrorAnswerToTheConfigurationRequestKeepsTheSettings()
    {
        using var client = PullingClientWithHintSeverity();
        client.RespondError(client.ServerRequest("workspace/configuration"));
        Assert.Equal(4, (int?)Assert.Single(Diagnose(client, Arity))!["severity"]);
    }

    [Fact]
    public void ANullAnswerToTheConfigurationRequestKeepsTheSettings()
    {
        using var client = PullingClientWithHintSeverity();
        client.Respond(client.ServerRequest("workspace/configuration"), null);
        Assert.Equal(4, (int?)Assert.Single(Diagnose(client, Arity))!["severity"]);
    }

    [Fact]
    public void AnAnswerWithAStringIdIsIgnoredWithoutHarm()
    {
        using var client = PullingClientWithHintSeverity();
        client.RespondWithId("abc", new JsonArray(new JsonObject()));
        client.RespondWithId(1.5, null);
        client.RespondWithId(JsonValue.Create<string?>(null)!, null);
        Assert.Equal(4, (int?)Assert.Single(Diagnose(client, Arity))!["severity"]);
    }

    [Fact]
    public void AnEmptyChangeNotificationMakesAPullingClientBeAskedAgain()
    {
        using var client = new TestClient();
        client.Initialize(null, pull: true);
        client.Respond(client.ServerRequest("workspace/configuration"), new JsonArray(new JsonObject()));
        client.Notify("workspace/didChangeConfiguration", new JsonObject { ["settings"] = null });
        var again = client.ServerRequest("workspace/configuration");
        client.Respond(again, new JsonArray(new JsonObject { ["inlayHints"] = new JsonObject { ["enabled"] = false } }));
        Assert.Empty(Hints(client));
    }

    [Fact]
    public void ChangedHintSettingsAskAClientThatCanToRefreshItsHints()
    {
        using var client = new TestClient();
        client.Initialize(null, refresh: true);
        client.Notify("workspace/didChangeConfiguration", new JsonObject
        {
            ["settings"] = new JsonObject { ["lispish"] = new JsonObject { ["inlayHints"] = new JsonObject { ["enabled"] = false } } }
        });
        client.ServerRequest("workspace/inlayHint/refresh");
    }
}
