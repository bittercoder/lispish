using Microsoft.Extensions.DependencyInjection;

namespace Lispish.Web.Tests;

/// <summary>The (service Type ...) shorthand for registering services.</summary>
public class ServiceTests
{
    // Defined classes are shared by every evaluator in the process, so each test gets its own names: Counter1, Plain1...
    private sealed class Served(RunningServer server, string id) : IAsyncDisposable
    {
        public IServiceProvider Services => server.Services;
        public object Get(string name) => Services.GetRequiredService(
            Evaluator.DefinedAssemblies().SelectMany(a => a.GetTypes()).Single(t => t.Name == name + id));
        public int CountOf(object counter) => (int)counter.GetType().GetProperty("Count")!.GetValue(counter)!;
        public ValueTask DisposeAsync() => server.DisposeAsync();
    }

    private static async Task<Served> Serve(string id, string program)
    {
        var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll($"(defclass Counter (property Count int)) (defclass Plain) {program}"
            .Replace("Counter", "Counter" + id).Replace("Plain", "Plain" + id));
        return new Served(await LispishWeb.Start(evaluator), id);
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
        var evaluator = LispishWeb.NewEvaluator();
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
        var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll($"""
            (defclass Clock{id} (method Now (this) string "noon"))
            (service Clock{id} {lifetime} (lambda (provider) (new Clock{id})))
            (defendpoints Times{id} (get "/now{id}" ((clock Clock{id})) string (.Now clock)))
            """);
        await using var server = await LispishWeb.Start(evaluator);
        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        Assert.Equal("noon", await client.GetStringAsync($"/now{id}"));
    }
}
