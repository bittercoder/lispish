#pragma warning disable xUnit1051 // These tests bound their waits with their own time limit.
using System.Net;
using System.Text.Json;
using Lispish.Web;

namespace Lispish.Web.Tests;

/// <summary>The /_lispish/flows endpoints, which let a tool attach to a flow that is running in the web host.</summary>
public class FlowEndpointTests
{
    private const string Program = """
        (define src (chan 100))
        (define g (flow svc
          (in (flow/source src))
          (m (flow/map inc) :in in)
          (snk (flow/sink (lambda (x) nil)) :in m)))
        (define fl (flow/start g :name 'svc))
        """;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private sealed class Host(Evaluator evaluator, RunningServer server) : IAsyncDisposable
    {
        public Evaluator Evaluator { get; } = evaluator;
        public RunningServer Server { get; } = server;
        public HttpClient Client { get; } = new() { BaseAddress = server.BaseAddress, Timeout = Limit };

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Server.DisposeAsync();
            Evaluator.Dispose();
        }
    }

    private static async Task<Host> Start(FlowEndpointOptions? options, string program = Program, string urls = "http://127.0.0.1:0")
    {
        var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll(program);
        return new Host(evaluator, await LispishWeb.Start(evaluator, urls, flows: options));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    // lispish-web reports an EvalException against the source, and anything else crashes it with a stack trace.
    [Theory]
    [InlineData("(serve :urls \"http://0.0.0.0:0\" :flows true)", "serve: the flow endpoints are only served on loopback, not on http://0.0.0.0:0")]
    [InlineData("(serve :urls \"http://127.0.0.1:0\" :flows true :flows-token \"\")", "serve: the :flows-token is empty, which would leave the flow endpoints open")]
    public void Serve_reports_refused_flow_options_as_a_Lispish_error(string source, string message)
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        Assert.Equal(message, error.Detail);
    }

    [Fact]
    public async Task The_endpoints_are_off_unless_enabled()
    {
        await using var host = await Start(null);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/_lispish/flows")).StatusCode);
    }

    [Fact]
    public async Task Lists_the_flows_with_id_name_and_status()
    {
        await using var host = await Start(new FlowEndpointOptions());
        var list = await Json(await host.Client.GetAsync("/_lispish/flows"));
        var flow = Assert.Single(list.EnumerateArray());
        Assert.Equal("svc", flow.GetProperty("name").GetString());
        Assert.Equal("running", flow.GetProperty("status").GetString());
        Assert.True(flow.TryGetProperty("id", out _));
    }

    [Fact]
    public async Task Gives_a_snapshot_with_keys_as_plain_strings()
    {
        await using var host = await Start(new FlowEndpointOptions());
        var id = (await Json(await host.Client.GetAsync("/_lispish/flows")))[0].GetProperty("id");
        var snapshot = await Json(await host.Client.GetAsync($"/_lispish/flows/{id}"));
        Assert.Equal("running", snapshot.GetProperty("status").GetString());
        Assert.Equal("svc", snapshot.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Object, snapshot.GetProperty("nodes").ValueKind);
        Assert.Equal(JsonValueKind.Array, snapshot.GetProperty("order").ValueKind);
        Assert.Equal(JsonValueKind.Array, snapshot.GetProperty("edges").ValueKind);
    }

    [Fact]
    public async Task Gives_the_graph_with_mermaid_and_its_ids()
    {
        await using var host = await Start(new FlowEndpointOptions());
        var id = (await Json(await host.Client.GetAsync("/_lispish/flows")))[0].GetProperty("id");
        var graph = await Json(await host.Client.GetAsync($"/_lispish/flows/{id}/graph"));
        Assert.Equal("svc", graph.GetProperty("name").GetString());
        Assert.StartsWith("flowchart", graph.GetProperty("mermaid").GetString());
        Assert.Equal("n_m", graph.GetProperty("mermaidIds").GetProperty("m").GetString());
        var nodes = graph.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").GetString()).ToArray();
        Assert.Equal(["in", "m", "snk"], nodes);
        Assert.Equal("source", graph.GetProperty("nodes")[0].GetProperty("kind").GetString());
    }

    [Fact]
    public async Task An_unknown_flow_is_not_found()
    {
        await using var host = await Start(new FlowEndpointOptions());
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/_lispish/flows/999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/_lispish/flows/999/graph")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/_lispish/flows/999/events")).StatusCode);
    }

    private static async Task<(string Event, JsonElement Data)?> Next(StreamReader reader)
    {
        string? name = null;
        while (await reader.ReadLineAsync().WaitAsync(Limit) is { } line)
        {
            if (line.StartsWith("event: ")) name = line[7..];
            else if (line.StartsWith("data: ")) return (name ?? "message", JsonDocument.Parse(line[6..]).RootElement.Clone());
        }

        return null;
    }

    [Fact]
    public async Task Streams_snapshots_and_then_a_final_event_when_the_flow_ends()
    {
        await using var host = await Start(new FlowEndpointOptions());
        using var response = await host.Client.GetAsync("/_lispish/flows/1/events?every=20", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());

        var first = await Next(reader);
        Assert.Equal("snapshot", first!.Value.Event);
        Assert.Equal("running", first.Value.Data.GetProperty("status").GetString());
        Assert.Equal("snapshot", (await Next(reader))!.Value.Event);

        host.Evaluator.EvalAll("(close! src)");
        (string Event, JsonElement Data)? last;
        do last = await Next(reader);
        while (last is { Event: "snapshot" });
        Assert.Equal("final", last!.Value.Event);
        Assert.Equal("completed", last.Value.Data.GetProperty("status").GetString());
        Assert.Null(await Next(reader));
    }

    [Fact]
    public async Task A_client_that_disconnects_is_unsubscribed()
    {
        await using var host = await Start(new FlowEndpointOptions());
        using var cancel = new CancellationTokenSource();
        using var response = await host.Client.GetAsync("/_lispish/flows/1/events?every=20", HttpCompletionOption.ResponseHeadersRead, cancel.Token);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        await Next(reader);
        Assert.Equal(1, host.Server.FlowSubscriptions);

        cancel.Cancel();
        response.Dispose();
        await Eventually(() => host.Server.FlowSubscriptions == 0);
    }

    [Fact]
    public async Task Stopping_the_server_ends_a_stream_and_unsubscribes()
    {
        var host = await Start(new FlowEndpointOptions());
        using var response = await host.Client.GetAsync("/_lispish/flows/1/events?every=20", HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        await Next(reader);
        var server = host.Server;
        await host.DisposeAsync();
        Assert.Equal(0, server.FlowSubscriptions);
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var until = DateTime.UtcNow + Limit;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "the condition did not come true");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task A_token_is_required_when_one_is_set()
    {
        await using var host = await Start(new FlowEndpointOptions { Token = "s3cret" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/_lispish/flows")).StatusCode);
        var wrong = new HttpRequestMessage(HttpMethod.Get, "/_lispish/flows");
        wrong.Headers.Authorization = new("Bearer", "nope");
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.SendAsync(wrong)).StatusCode);
        var right = new HttpRequestMessage(HttpMethod.Get, "/_lispish/flows");
        right.Headers.Authorization = new("Bearer", "s3cret");
        Assert.Equal(HttpStatusCode.OK, (await host.Client.SendAsync(right)).StatusCode);
    }

    [Fact]
    public async Task Control_is_refused_unless_allowed()
    {
        await using var host = await Start(new FlowEndpointOptions());
        var response = await host.Client.PostAsync("/_lispish/flows/1/control", new StringContent("""{"action":"pause"}""", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("running", host.Evaluator.EvalAll("(flow/status fl)").ToSyntax().TrimStart(':'));
    }

    [Fact]
    public async Task Control_pauses_resumes_and_stops_when_allowed()
    {
        await using var host = await Start(new FlowEndpointOptions { AllowControl = true });
        async Task<string> Act(string action)
        {
            var response = await host.Client.PostAsync("/_lispish/flows/1/control", new StringContent($$"""{"action":"{{action}}"}""", System.Text.Encoding.UTF8, "application/json"));
            return (await Json(response)).GetProperty("status").GetString()!;
        }

        Assert.Equal("paused", await Act("pause"));
        Assert.Equal("running", await Act("resume"));
        Assert.Equal("stopped", await Act("stop"));
        var bad = await host.Client.PostAsync("/_lispish/flows/1/control", new StringContent("""{"action":"explode"}""", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task The_endpoints_call_the_languages_functions_whatever_the_program_defines()
    {
        await using var host = await Start(new FlowEndpointOptions { AllowControl = true }, Program + """
            (define (flow/registered) "mine")
            (define (flow/find id) "mine")
            (define (flow/info fl) "mine")
            (define (flow/control fl action) "mine")
            (define (flow/drain fl) "mine")
            """);
        async Task<string> Act(string action)
        {
            var response = await host.Client.PostAsync("/_lispish/flows/1/control", new StringContent($$"""{"action":"{{action}}"}""", System.Text.Encoding.UTF8, "application/json"));
            return (await Json(response)).GetProperty("status").GetString()!;
        }

        var list = await Json(await host.Client.GetAsync("/_lispish/flows"));
        Assert.Equal("svc", list[0].GetProperty("name").GetString());
        Assert.Equal("paused", await Act("pause"));
        Assert.Contains(await Act("drain"), new[] { "draining", "completed" });
    }

    [Fact]
    public async Task Other_interfaces_need_an_explicit_option()
    {
        var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll(Program);
        await Assert.ThrowsAsync<InvalidOperationException>(() => LispishWeb.Start(evaluator, "http://0.0.0.0:0", flows: new FlowEndpointOptions()));
        await using var server = await LispishWeb.Start(evaluator, "http://0.0.0.0:0", flows: new FlowEndpointOptions { AllowRemote = true });
        evaluator.Dispose();
    }

    [Fact]
    public async Task Control_needs_a_json_body_and_no_foreign_origin()
    {
        await using var host = await Start(new FlowEndpointOptions { AllowControl = true });
        var plain = await host.Client.PostAsync("/_lispish/flows/1/control", new StringContent("""{"action":"pause"}""", System.Text.Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, plain.StatusCode);

        var foreign = new HttpRequestMessage(HttpMethod.Post, "/_lispish/flows/1/control")
        {
            Content = new StringContent("""{"action":"pause"}""", System.Text.Encoding.UTF8, "application/json")
        };
        foreign.Headers.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(foreign)).StatusCode);

        var rebound = new HttpRequestMessage(HttpMethod.Get, "/_lispish/flows");
        rebound.Headers.Host = "evil.example";
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(rebound)).StatusCode);
    }

    [Fact]
    public async Task Controlling_a_flow_that_has_ended_is_a_conflict_not_a_server_error()
    {
        await using var host = await Start(new FlowEndpointOptions { AllowControl = true });
        host.Evaluator.EvalAll("(close! src)");
        await host.Evaluator.EvalAllAsync("(await (flow/wait fl))");
        var response = await host.Client.PostAsync("/_lispish/flows/1/control", new StringContent("""{"action":"pause"}""", System.Text.Encoding.UTF8, "application/json"));
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);
        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task Only_the_newest_ended_flows_are_kept_even_if_nobody_lists_them()
    {
        await using var host = await Start(new FlowEndpointOptions(), program: """
            (define g (flow quick (in (flow/source (list 1))) (snk (flow/sink (lambda (x) nil)) :in in)))
            (doseq (i (range 20)) (flow/start g))
            """);
        await Eventually(() => host.Evaluator.EvalAll("(every? (lambda (fl) (not (equals :running (flow/status fl)))) (flow/registered))").ToSyntax() == "true");
        var list = await Json(await host.Client.GetAsync("/_lispish/flows"));
        Assert.Equal(16, list.GetArrayLength());
    }

    [Fact]
    public async Task An_empty_token_is_refused_rather_than_leaving_the_endpoints_open()
    {
        var evaluator = LispishWeb.NewEvaluator();
        await Assert.ThrowsAsync<InvalidOperationException>(() => LispishWeb.Start(evaluator, flows: new FlowEndpointOptions { Token = "" }));
        evaluator.Dispose();
    }
}
