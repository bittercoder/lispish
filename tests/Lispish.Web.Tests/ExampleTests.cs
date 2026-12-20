using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lispish.Web;

namespace Lispish.Web.Tests;

/// <summary>Runs examples/todo-api/todo.lsp as it is, except that it is served on a free port.</summary>
public sealed class ExampleFixture : IAsyncLifetime
{
    private RunningServer? _server;
    private Evaluator? _evaluator;
    public HttpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "examples", "todo-api", "todo.lsp")))
            directory = directory.Parent;
        var source = File.ReadAllText(Path.Combine(directory!.FullName, "examples", "todo-api", "todo.lsp"));

        _evaluator = LispishWeb.NewEvaluator();
        _evaluator.EvalAll(Regex.Replace(source, @"^\(serve .*\)\s*$", "", RegexOptions.Multiline));
        _server = await LispishWeb.Start(_evaluator);
        Client = new HttpClient { BaseAddress = _server.BaseAddress };
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (_server is not null) await _server.DisposeAsync();
        _evaluator?.Dispose();
    }
}

public class ExampleTests(ExampleFixture fixture) : IClassFixture<ExampleFixture>
{
    private HttpClient Client => fixture.Client;

    [Fact]
    public async Task TheTodoWorkflowWorks()
    {
        var list = await Client.GetFromJsonAsync<JsonElement>("/todos", TestContext.Current.CancellationToken);
        Assert.Equal("try Lispish on the web", list[0].GetProperty("title").GetString());

        var created = await Client.PostAsJsonAsync("/todos", new { title = "ship it" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var location = created.Headers.Location!.OriginalString;
        Assert.Equal("ship it", (await Client.GetFromJsonAsync<JsonElement>(location, TestContext.Current.CancellationToken)).GetProperty("title").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync(location, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync(location, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task QueryHeaderAndResultEndpointsWork()
    {
        Assert.Equal("searching for milk, at most 5", await Client.GetStringAsync("/search?q=milk&limit=5", TestContext.Current.CancellationToken));
        var request = new HttpRequestMessage(HttpMethod.Get, "/whoami") { Headers = { { "X-Agent", "curl" } } };
        Assert.Equal("hello, curl", await (await Client.SendAsync(request, TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal((HttpStatusCode)418, (await Client.GetAsync("/teapot", TestContext.Current.CancellationToken)).StatusCode);
    }
}
