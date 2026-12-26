using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Lispish;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Lispish.Web;

/// <summary>
/// Settings for the flow endpoints (GET /_lispish/flows ...), which are off unless an instance is given to
/// <see cref="LispishWeb.Start"/>. They expose the inside of the program, so they are bound to loopback unless
/// <see cref="AllowRemote"/> is set, and ask for a bearer token if <see cref="Token"/> is set.
/// </summary>
public sealed class FlowEndpointOptions
{
    /// <summary>Allows POST /_lispish/flows/{id}/control: pause, resume, drain and stop.</summary>
    public bool AllowControl { get; init; }

    /// <summary>When set, every request must carry <c>Authorization: Bearer token</c>.</summary>
    public string? Token { get; init; }

    /// <summary>Allows the endpoints on an address that is not loopback.</summary>
    public bool AllowRemote { get; init; }
}

public sealed class FlowEndpoints(ILispishHost evaluator, FlowEndpointOptions options, CancellationToken stopping)
{
    private readonly CancellationToken _stopping = stopping;
    private ILispishHost Evaluator => evaluator;
    private readonly SExprBase _registered = evaluator.LanguageValue("flow/registered")!;
    private readonly SExprBase _find = evaluator.LanguageValue("flow/find")!;
    private readonly SExprBase _info = evaluator.LanguageValue("flow/info")!;
    private readonly SExprBase _inspect = evaluator.LanguageValue("flow/inspect")!;
    private readonly SExprBase _graph = evaluator.LanguageValue("flow/graph-info")!;
    private readonly SExprBase _drain = evaluator.LanguageValue("flow/drain")!;
    private readonly SExprBase _control = evaluator.LanguageValue("flow/control")!;
    private readonly SExprBase _subscribe = evaluator.LanguageValue("flow/subscribe")!;
    private int _subscriptions;

    public int Subscriptions => Volatile.Read(ref _subscriptions);

    public static void CheckAddresses(string urls, FlowEndpointOptions options)
    {
        if (options.Token is { } token && string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("The flow endpoints' token is empty, which would leave them open. Give a token or none.");
        if (options.AllowRemote) return;
        foreach (var url in urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IsOpen(url)) throw new InvalidOperationException(OnLoopbackOnly(url));
        }
    }

    /// <summary>Whether other machines can reach what listens on a URL.</summary>
    internal static bool IsOpen(string url)
    {
        var address = BindingAddress.Parse(url);
        return !address.IsUnixPipe && !address.IsNamedPipe && address.Host != "localhost"
            && !(IPAddress.TryParse(address.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
    }

    internal static string OnLoopbackOnly(string url) =>
        $"The flow endpoints expose the inside of the program, so they are only served on loopback, not on {url}. Set AllowRemote (:flows-remote true) to serve them there.";

    private static bool IsLoopbackHost(string host) =>
        host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal) || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));

    public void Map(WebApplication app)
    {
        var group = app.MapGroup("/_lispish/flows").AddEndpointFilter(Authorise);
        group.MapGet("", () => Json(new List(AsList(evaluator.Call(_registered)).Select(f => evaluator.Call(_info, f)).ToArray())));
        group.MapGet("{id:long}", (long id) => Found(id, fl => Json(evaluator.Call(_inspect, fl))));
        group.MapGet("{id:long}/graph", (long id) => Found(id, fl => Json(evaluator.Call(_graph, fl))));
        group.MapGet("{id:long}/events", (long id, int? every) =>
            Found(id, fl => new EventStream(this, fl, Math.Max(every ?? 250, 10))));
        group.MapPost("{id:long}/control", async (long id, HttpContext context) =>
        {
            if (!options.AllowControl) return Results.Json(new { error = "control is not enabled" }, statusCode: 403);
            if (!context.Request.HasJsonContentType()) return Results.Json(new { error = "the body is application/json" }, statusCode: 415);
            string? action;
            try
            {
                action = (await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted))
                    .RootElement.GetProperty("action").GetString();
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return Results.Json(new { error = "expected {\"action\": \"pause|resume|drain|stop\"}" }, statusCode: 400);
            }

            if (action is not ("pause" or "resume" or "drain" or "stop"))
                return Results.Json(new { error = "the action is pause, resume, drain or stop" }, statusCode: 400);
            if (Find(id) is not { } fl) return Results.NotFound();
            try
            {
                // drain's task is for the end of the flow, so it is not waited for.
                if (action != "drain") return Json(await evaluator.CallAsync(_control, fl, new StringValue(action)));
                evaluator.Call(_drain, fl);
                return Json(evaluator.Call(_info, fl));
            }
            catch (EvalException e)
            {
                return Results.Json(new { error = e.Message }, statusCode: 409);
            }
        });
    }

    private static IEnumerable<SExprBase> AsList(SExprBase value) => value is IEnumerable<SExprBase> items ? items : [];

    private SExprBase? Find(long id) => evaluator.Call(_find, new IntValue(id)) is var found and not NilValue ? found : null;

    private IResult Found(long id, Func<SExprBase, IResult> then) => Find(id) is { } fl ? then(fl) : Results.NotFound();

    private static IResult Json(SExprBase value) => Results.Text(FlowJson.Serialize(value), "application/json");

    private async ValueTask<object?> Authorise(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        // Whatever the server listens on, which its configuration can change while it runs.
        if (!options.AllowRemote && context.HttpContext.Connection.RemoteIpAddress is { } remote && !IPAddress.IsLoopback(remote))
            return Results.Json(new { error = "the connection is not from loopback" }, statusCode: 403);
        // A page in a browser can reach loopback by rebinding its name or by posting across origins.
        if (!options.AllowRemote && !IsLoopbackHost(request.Host.Host))
            return Results.Json(new { error = "the Host is not loopback" }, statusCode: 403);
        if (request.Headers.Origin.ToString() is { Length: > 0 } origin
            && !(Uri.TryCreate(origin, UriKind.Absolute, out var from) && from.Host.Equals(request.Host.Host, StringComparison.OrdinalIgnoreCase)
                 && from.Port == (request.Host.Port ?? (request.IsHttps ? 443 : 80))))
            return Results.Json(new { error = "requests from another origin are refused" }, statusCode: 403);
        if (options.Token is { } token)
        {
            var header = context.HttpContext.Request.Headers.Authorization.ToString();
            var given = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : "";
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(token)))
                return Results.Json(new { error = "a bearer token is required" }, statusCode: 401);
        }

        return await next(context);
    }

    private sealed class EventStream(FlowEndpoints owner, SExprBase fl, int every) : IResult
    {
        public async Task ExecuteAsync(HttpContext context)
        {
            var queue = Channel.CreateBounded<(string Event, string Data)>(new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
            var callback = new BuiltinFunction("flow-events", (args, _) =>
            {
                try
                {
                    var snapshot = args[0];
                    var status = snapshot is MapValue map && map.Items.TryGetValue(new KeywordValue("status"), out var s) && s is KeywordValue k ? k.Name : "";
                    var final = status is "completed" or "stopped" or "failed";
                    queue.Writer.TryWrite((final ? "final" : "snapshot", FlowJson.Serialize(snapshot)));
                    if (final) queue.Writer.TryComplete();
                }
                catch (Exception e)
                {
                    queue.Writer.TryComplete(e);
                }

                return NilValue.Instance;
            });
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, owner._stopping);
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";

            Interlocked.Increment(ref owner._subscriptions);
            SExprBase? unsubscribe = null;
            try
            {
                await context.Response.Body.FlushAsync(linked.Token);
                unsubscribe = owner.Evaluator.Call(owner._subscribe, fl, callback, new KeywordValue("every"), new IntValue(every));
                await foreach (var (name, data) in queue.Reader.ReadAllAsync(linked.Token))
                {
                    await context.Response.WriteAsync($"event: {name}\ndata: {data}\n\n", linked.Token);
                    await context.Response.Body.FlushAsync(linked.Token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e) when (!context.RequestAborted.IsCancellationRequested)
            {
                await context.Response.WriteAsync($"event: error\ndata: {JsonSerializer.Serialize(e.Message)}\n\n");
            }
            finally
            {
                if (unsubscribe is not null) owner.Evaluator.Call(unsubscribe);
                Interlocked.Decrement(ref owner._subscriptions);
            }
        }
    }
}
