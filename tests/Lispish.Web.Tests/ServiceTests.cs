using Microsoft.Extensions.DependencyInjection;

namespace Lispish.Web.Tests;

/// <summary>The (service Type ...) shorthand for registering services.</summary>
public class ServiceTests
{
    // Defined classes are shared by every evaluator in the process, so each test gets its own names: Counter1, Plain1...
    private sealed class Served(Evaluator evaluator, RunningServer server, string id) : IAsyncDisposable
    {
        public IServiceProvider Services => server.Services;
        public object Get(string name) => Services.GetRequiredService(
            Evaluator.DefinedAssemblies().SelectMany(a => a.GetTypes()).Single(t => t.Name == name + id));
        public int CountOf(object counter) => (int)counter.GetType().GetProperty("Count")!.GetValue(counter)!;
        public async ValueTask DisposeAsync()
        {
            await server.DisposeAsync();
            evaluator.Dispose();
        }
    }

    private static async Task<Served> Serve(string id, string program)
    {
        var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll($"(defclass Counter (property Count int)) (defclass Plain) {program}"
            .Replace("Counter", "Counter" + id).Replace("Plain", "Plain" + id));
        return new Served(evaluator, await LispishWeb.Start(evaluator), id);
    }

    [Fact]
    public async Task AnInstanceIsRegisteredAsASingleton()
    {
        await using var served = await Serve("A", "(service Counter (new Counter 5))");
        var first = served.Get("Counter");
        Assert.Equal(5, served.CountOf(first));
        Assert.Same(first, served.Get("Counter"));
    }

    [Fact]
    public async Task ATypeAloneIsBuiltByTheContainer()
    {
        await using var served = await Serve("B", "(service Plain)");
        Assert.Same(served.Get("Plain"), served.Get("Plain"));
    }

    [Fact]
    public async Task ALifetimeKeywordChangesTheLifetime()
    {
        await using var served = await Serve("C", "(service Plain :transient)");
        Assert.NotSame(served.Get("Plain"), served.Get("Plain"));
    }

    [Fact]
    public async Task AFactoryIsGivenTheServiceProvider()
    {
        await using var served = await Serve("D", """
            (service Counter (new Counter 7))
            (service Plain :transient (lambda (provider) (.GetRequiredService<Counter> provider) (new Plain)))
            """);
        Assert.NotNull(served.Get("Plain"));
    }

    [Fact]
    public async Task ServiceWorksBesideConfigureServices()
    {
        await using var served = await Serve("E", """
            (service Counter (new Counter 1))
            (configure-services (lambda (services) (.AddSingleton<Plain> services)))
            """);
        Assert.NotNull(served.Get("Plain"));
        Assert.Equal(1, served.CountOf(served.Get("Counter")));
    }

    [Fact]
    public async Task AnUnknownLifetimeIsRejectedWithAUsefulMessage()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll("(defclass Plain)");
        var error = Assert.ThrowsAny<Exception>(() => evaluator.EvalAll("(service Plain :forever)"));
        Assert.Contains("expected :singleton, :scoped or :transient", error.Message);
        await Task.CompletedTask;
    }
}

/// <summary>Services that Wolverine can't construct itself still reach endpoints.</summary>
public class ServiceEndpointTests
{
    [Theory]
    [InlineData("F", ":singleton")]
    [InlineData("G", ":scoped")]
    [InlineData("H", ":transient")]
    public async Task AnEndpointIsGivenWhatAFactoryMakes(string id, string lifetime)
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll($"""
            (defclass Clock{id} (method Now (this) string "noon"))
            (service Clock{id} {lifetime} (lambda (provider) (new Clock{id})))
            (defendpoints Times{id} (get "/now{id}" ((clock Clock{id})) string (.Now clock)))
            """);
        await using var server = await LispishWeb.Start(evaluator);
        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        Assert.Equal("noon", await client.GetStringAsync($"/now{id}", TestContext.Current.CancellationToken));
    }
}

/// <summary>What middleware and an endpoint are given in one request.</summary>
public class RequestScopeTests
{
    [Fact]
    public async Task MiddlewareAndTheEndpointShareAScopedService()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll("""
            (import Microsoft.AspNetCore.Builder)
            (import Microsoft.Extensions.DependencyInjection)
            (defclass Tag1 (property Id int))
            (define made (new System.Collections.Generic.List<Tag1>))
            (define seen (new System.Collections.Generic.List<System.Int32>))
            (service Tag1 :scoped (lambda (provider) (let (tag (new Tag1 (+ 1 (.Count made)))) (.Add made tag) tag)))
            (configure-app (lambda (app)
              (.Use app (cast System.Func<Microsoft.AspNetCore.Http.HttpContext,Microsoft.AspNetCore.Http.RequestDelegate,System.Threading.Tasks.Task> (lambda (context next)
                (.Add seen (.Id (.GetRequiredService<Tag1> (.RequestServices context))))
                (.Invoke next context))))))
            (defendpoints Tags1 (get "/tag" ((tag Tag1)) string
              (System.String:Concat (.ToString (first seen)) " " (.ToString (.Id tag)))))
            """);
        await using var server = await LispishWeb.Start(evaluator);
        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        Assert.Equal("1 1", await client.GetStringAsync("/tag", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RedefiningEndpointsServesTheNewOnesOnly()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll("""
            (defendpoints Dup1 (get "/dup" () string "old"))
            (defendpoints Dup1 (get "/dup" () string "new"))
            """);
        await using var server = await LispishWeb.Start(evaluator);
        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        Assert.Equal("new", await client.GetStringAsync("/dup", TestContext.Current.CancellationToken));
    }
}
