using System.Reflection;
using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ServerTests
{
    [Fact]
    public void InitializeAdvertisesWorkspaceFolderSupport()
    {
        using var client = new TestClient();
        var response = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() });
        var folders = response["result"]!["capabilities"]!["workspace"]!["workspaceFolders"]!;
        Assert.True((bool)folders["supported"]!);
        Assert.True((bool)folders["changeNotifications"]!);
    }

    [Fact]
    public void InitializeAnswersWithTheCapabilities()
    {
        using var client = new TestClient();
        var response = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() });
        var result = response["result"]!;
        Assert.Equal("lispish", (string?)result["serverInfo"]?["name"]);
        // Every project is given one version, so what these tests were built as is what the server was.
        Assert.Equal(
            typeof(ServerTests).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
                .InformationalVersion.Split('+')[0],
            (string?)result["serverInfo"]?["version"]);
        Assert.Equal(2, (int?)result["capabilities"]?["textDocumentSync"]?["change"]); // incremental
        Assert.Equal(true, (bool?)result["capabilities"]?["textDocumentSync"]?["openClose"]);
    }

    [Fact]
    public void AnUnknownRequestIsAnError()
    {
        using var client = new TestClient();
        client.Initialize();
        var response = client.Request("lispish/nonsense");
        Assert.Equal(-32601, (int?)response["error"]?["code"]);
    }

    [Fact]
    public void ARequestBeforeInitializeIsAnError()
    {
        using var client = new TestClient();
        var response = client.Request("textDocument/hover", new JsonObject());
        Assert.Equal(-32002, (int?)response["error"]?["code"]);
    }

    [Fact]
    public void ShutdownThenExitStopsWithSuccess()
    {
        using var client = new TestClient();
        client.Initialize();
        Assert.Null(client.Request("shutdown")["error"]);
        client.Notify("exit");
        client.WaitForExit();
        Assert.Equal(0, client.ExitCode);
    }

    [Fact]
    public void ExitWithoutShutdownStopsWithFailure()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Notify("exit");
        client.WaitForExit();
        Assert.Equal(1, client.ExitCode);
    }
}
