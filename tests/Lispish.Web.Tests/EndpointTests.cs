using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lispish.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lispish.Web.Tests;

/// <summary>One server, started from a .lsp program, that every test talks to.</summary>
public sealed class ServerFixture : IAsyncLifetime
{
    private RunningServer? _server;
    public HttpClient Client { get; private set; } = null!;
    public RunningServer Server => _server!;
    public Lispish.Evaluator Evaluator { get; private set; } = null!;

    public const string Program = """
        (define configured (new System.Collections.Generic.List<System.Boolean>))
        (configure-services (lambda (services) (.Add configured true)))

        (define canned (Results:Text "canned"))
        (defrecord Pin (name points))

        (defclass Todo (property Id int) (property Title string) (property Done bool))
        (defclass NewTodo (property Title string))
        (define todos (new System.Collections.Generic.List<Todo>))
        (.Add todos (new Todo 1 "write tests" false))

        (defendpoints TodoEndpoints
          (:prefix "/api")
          (get "/hello/{name}" ((name string)) string
            (System.String:Concat "Hello " name))
          (get "/todos" () System.Collections.Generic.List<Todo>
            todos)
          (get "/todos/{id}" ((id int)) Todo
            (first (filter (lambda (t) (= (.Id t) id)) todos)))
          (post "/todos" ((body NewTodo)) Wolverine.Http.CreationResponse
            (let (todo (new Todo (+ 1 (.Count todos)) (.Title body) false))
              (.Add todos todo)
              (new Wolverine.Http.CreationResponse (System.String:Concat "/api/todos/" (.Id todo)))))
          (delete "/todos/{id}" ((id int)) void
            (.RemoveAll todos (lambda (t) (= (.Id t) id))))
          (get "/search" ((q string) (limit int)) string
            (System.String:Concat q ":" limit))
          (get "/agent" ((agent string (:attributes (FromHeader :Name "X-Agent")))) string
            agent)
          (get "/secret" () string
            (:attributes (Authorize :Roles "admin"))
            "hidden")
          (get "/missing" () Microsoft.AspNetCore.Http.IResult
            (not-found))
          (get "/half/{n}" ((n int))
            (if (even? n)
                (text (.ToString (/ n 2)))
                (bad-request "the number is odd")))
          (get "/canned" ()
            canned)
          (get "/data/record" ()
            (ok (Pin "a" (list 1 2))))
          (get "/data/map" ()
            (ok {:name "a" :tags #{}}))
          (get "/data/object" () object
            (list (Pin "b" nil))))
        """;

    public async ValueTask InitializeAsync()
    {
        Evaluator = LispishWeb.NewEvaluator();
        Evaluator.EvalAll(Program);
        _server = await LispishWeb.Start(Evaluator);
        Client = new HttpClient { BaseAddress = _server.BaseAddress };
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (_server is not null) await _server.DisposeAsync();
        Evaluator?.Dispose();
    }
}

public class EndpointTests(ServerFixture fixture) : IClassFixture<ServerFixture>
{
    private HttpClient Client => fixture.Client;

    [Fact]
    public async Task RouteValuesAreArguments() =>
        Assert.Equal("Hello Bo", await Client.GetStringAsync("/api/hello/Bo", TestContext.Current.CancellationToken));

    [Fact]
    public async Task ListsAreSentAsJson()
    {
        var todos = await Client.GetFromJsonAsync<JsonElement>("/api/todos", TestContext.Current.CancellationToken);
        Assert.Equal("write tests", todos[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task ARecordIsSentAsJson()
    {
        var todo = await Client.GetFromJsonAsync<JsonElement>("/api/todos/1", TestContext.Current.CancellationToken);
        Assert.Equal(1, todo.GetProperty("id").GetInt32());
        Assert.False(todo.GetProperty("done").GetBoolean());
    }

    [Theory]
    [InlineData("/api/data/record", """{"name":"a","points":[1,2]}""")]
    [InlineData("/api/data/map", """{"name":"a","tags":[]}""")]
    [InlineData("/api/data/object", """[{"name":"b","points":null}]""")]
    public async Task LispishDataIsSentAsItsData(string path, string expected)
    {
        var body = await Client.GetStringAsync(path, TestContext.Current.CancellationToken);
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(expected).RootElement, JsonDocument.Parse(body).RootElement), body);
    }

    [Fact]
    public async Task NilIsNotFound() =>
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync("/api/todos/99", TestContext.Current.CancellationToken)).StatusCode);

    [Fact]
    public async Task TheBodyIsReadAsTheTypeOfTheParameter()
    {
        var response = await Client.PostAsJsonAsync("/api/todos", new { title = "second" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/todos/2", response.Headers.Location?.OriginalString);
        var made = await Client.GetFromJsonAsync<JsonElement>("/api/todos/2", TestContext.Current.CancellationToken);
        Assert.Equal("second", made.GetProperty("title").GetString());
    }

    [Fact]
    public async Task VoidIsNoContent()
    {
        await Client.PostAsJsonAsync("/api/todos", new { title = "doomed" }, TestContext.Current.CancellationToken);
        var id = (await Client.GetFromJsonAsync<JsonElement>("/api/todos", TestContext.Current.CancellationToken)).GetArrayLength();
        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/todos/{id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync($"/api/todos/{id}", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task QueryStringValuesAreArguments() =>
        Assert.Equal("ducks:3", await Client.GetStringAsync("/api/search?q=ducks&limit=3", TestContext.Current.CancellationToken));

    [Fact]
    public async Task ParameterAttributesApply()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/agent") { Headers = { { "X-Agent", "curl" } } };
        var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal("curl", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void MethodAttributesBecomeEndpointMetadata()
    {
        var endpoints = fixture.Server.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints);
        var secret = endpoints.Single(e => (e as RouteEndpoint)?.RoutePattern.RawText == "/api/secret");
        Assert.Equal("admin", secret.Metadata.GetMetadata<AuthorizeAttribute>()?.Roles);
    }

    [Fact]
    public async Task AnOmittedReturnTypeIsIResult()
    {
        Assert.Equal("2", await Client.GetStringAsync("/api/half/4", TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.GetAsync("/api/half/3", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task ABodyThatIsAVariableIsNotTakenForTheReturnType() =>
        Assert.Equal("canned", await Client.GetStringAsync("/api/canned", TestContext.Current.CancellationToken));

    [Fact]
    public void AMistypedReturnTypeIsReportedNotTakenForTheBody()
    {
        var evaluator = LispishWeb.NewEvaluator();
        var error = Assert.ThrowsAny<Exception>(() =>
            evaluator.EvalAll("(defendpoints Typo (get \"/x\" () Sting \"hi\"))"));
        Assert.Contains("Sting", error.Message);
        Assert.Contains("not a type", error.Message);
    }

    [Fact]
    public async Task ResultsAreReturnedAsTheyAre() =>
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync("/api/missing", TestContext.Current.CancellationToken)).StatusCode);

    [Fact]
    public void ServicesCanBeConfiguredFromLispish() =>
        Assert.Equal("1", fixture.Evaluator.EvalAll("(.Count configured)").ToSyntax());
}

public class EndpointErrorTests
{
    [Fact]
    public async Task AnErrorInAnEndpoint_IsShownWithItsSource()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll("""
            (defendpoints FailingEndpoints
              (get "/fails" () string
                (/ "one" 2)))
            """);
        var errors = new StringWriter();
        await using var server = await LispishWeb.Start(evaluator, errors: TextWriter.Synchronized(errors));
        using var client = new HttpClient { BaseAddress = server.BaseAddress };

        var response = await client.GetAsync("/fails", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("""3 │     (/ "one" 2)))""", errors.ToString());
    }

    [Theory]
    [InlineData("/once", "string", "(/ \"one\" 2)")]
    [InlineData("/once-later", "System.Threading.Tasks.Task<string>", "(await (System.Threading.Tasks.Task:Delay 1)) (/ \"one\" 2)")]
    [InlineData("/once-thrown", "string", "(throw (new System.InvalidOperationException \"boom\"))")]
    public async Task AnErrorInAnEndpoint_IsReportedOnce(string route, string returns, string body)
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var logged = Logged(evaluator);
        evaluator.EvalAll($"(defendpoints OnceEndpoints (get \"{route}\" () {returns} {body}))");
        var errors = new StringWriter();
        await using var server = await LispishWeb.Start(evaluator, errors: TextWriter.Synchronized(errors));
        using var client = new HttpClient { BaseAddress = server.BaseAddress };

        var response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Single(errors.ToString().Split('\n'), line => line.StartsWith("error:", StringComparison.Ordinal));
        await server.DisposeAsync(); // what is logged is logged by the time the server has stopped
        // Once, to the program's own loggers too, with the exception and so what .NET threw inside it.
        var (message, exception) = Assert.Single(logged);
        Assert.StartsWith($"GET {route} failed", message);
        Assert.Contains("error:", message);
        Assert.IsType<EvalException>(exception);
    }

    [Fact]
    public async Task AFailureThatIsNotFromLispish_IsStillLogged()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var logged = Logged(evaluator);
        evaluator.Define("broken", _ => Evaluator.FromDotNet(new BrokenResult()));
        evaluator.EvalAll("(defendpoints BrokenEndpoints (get \"/broken\" () (broken)))");
        var errors = new StringWriter();
        await using var server = await LispishWeb.Start(evaluator, errors: TextWriter.Synchronized(errors));
        using var client = new HttpClient { BaseAddress = server.BaseAddress };

        var response = await client.GetAsync("/broken", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        await server.DisposeAsync();
        Assert.Equal("the result broke", Assert.Single(logged).Exception?.Message);
        Assert.Equal("", errors.ToString());
    }

    [Fact]
    public async Task AnErrorAfterTheAnswerHasStarted_CutsItOff()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var logged = Logged(evaluator);
        evaluator.Define("half", _ => Evaluator.FromDotNet(new HalfResult()));
        evaluator.EvalAll("(defendpoints HalfEndpoints (get \"/half-sent\" () (half)))");
        var errors = new StringWriter();
        await using var server = await LispishWeb.Start(evaluator, errors: TextWriter.Synchronized(errors));
        using var client = new HttpClient { BaseAddress = server.BaseAddress };

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetStringAsync("/half-sent", TestContext.Current.CancellationToken));

        await server.DisposeAsync();
        Assert.Contains("too late", errors.ToString());
        Assert.Equal("too late", Assert.IsType<EvalException>(Assert.Single(logged).Exception).Message);
    }

    // What the server logs as an error, to a logger of the program's own.
    private static ConcurrentQueue<(string Message, Exception? Exception)> Logged(Evaluator evaluator)
    {
        var provider = new Recorder();
        evaluator.Define("record-logs", args =>
        {
            ((IServiceCollection)((DotNetObject)args[0]).Value).AddSingleton<ILoggerProvider>(provider);
            return NilValue.Instance;
        });
        evaluator.EvalAll("(configure-services (lambda (services) (record-logs services)))");
        return provider.Errors;
    }

    private sealed class Recorder : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(string Message, Exception? Exception)> Errors { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Errors.Enqueue((formatter(state, exception), exception));
        }

        public void Dispose() { }
    }

    private sealed class HalfResult : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            await httpContext.Response.WriteAsync("half");
            await httpContext.Response.Body.FlushAsync();
            throw new EvalException("too late", default);
        }
    }

    private sealed class BrokenResult : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext) => throw new InvalidOperationException("the result broke");
    }

    [Theory]
    [InlineData("/nothing", "", "(if false (ok))")]
    [InlineData("/nothing-later", "System.Threading.Tasks.Task<Microsoft.AspNetCore.Http.IResult>",
        "(await (System.Threading.Tasks.Task:Delay 1)) nil")]
    public async Task AnIResultEndpointThatGivesNilSaysWhatIsWrong(string route, string returns, string body)
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll($"(defendpoints NothingEndpoints (get \"{route}\" () {returns} {body}))");
        var errors = new StringWriter();
        await using var server = await LispishWeb.Start(evaluator, errors: TextWriter.Synchronized(errors));
        using var client = new HttpClient { BaseAddress = server.BaseAddress };

        var response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains($"GET {route} gave nil where it needs an IResult", errors.ToString());
        Assert.Contains("return (not-found) for a missing item", errors.ToString());
        Assert.DoesNotContain("NullReferenceException", errors.ToString());
    }
}
