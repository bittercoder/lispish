using Microsoft.Extensions.DependencyInjection;

namespace Lispish.Web.Tests;

/// <summary>The (service Type ...) shorthand for registering services.</summary>
public class ServiceTests
{
    private const string Classes = """
        (defclass Counter (property Count int))
        (defclass Plain)
        """;

    private static async Task<RunningServer> Serve(string program)
    {
        var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll(Classes + program);
        return await LispishWeb.Start(evaluator);
    }

    private static Type Named(string name) =>
        Evaluator.DefinedAssemblies().SelectMany(a => a.GetTypes()).Last(t => t.Name == name);

    private static int CountOf(object counter) => (int)counter.GetType().GetProperty("Count")!.GetValue(counter)!;

    [Fact]
    public async Task AnInstanceIsRegisteredAsASingleton()
    {
        await using var server = await Serve("(service Counter (new Counter 5))");
        var first = server.Services.GetRequiredService(Named("Counter"));
        Assert.Equal(5, CountOf(first));
        Assert.Same(first, server.Services.GetRequiredService(Named("Counter")));
    }

    [Fact]
    public async Task ATypeAloneIsBuiltByTheContainer()
    {
        await using var server = await Serve("(service Plain)");
        var first = server.Services.GetRequiredService(Named("Plain"));
        Assert.Same(first, server.Services.GetRequiredService(Named("Plain")));
    }

    [Fact]
    public async Task ALifetimeKeywordChangesTheLifetime()
    {
        await using var server = await Serve("(service Plain :transient)");
        Assert.NotSame(server.Services.GetRequiredService(Named("Plain")), server.Services.GetRequiredService(Named("Plain")));
    }

    [Fact]
    public async Task AFactoryIsGivenTheServiceProvider()
    {
        await using var server = await Serve("""
            (service Counter (new Counter 7))
            (service Plain :transient (lambda (provider) (.GetRequiredService<Counter> provider) (new Plain)))
            """);
        Assert.NotNull(server.Services.GetRequiredService(Named("Plain")));
    }

    [Fact]
    public async Task ServicesAreRegisteredInOrderBesideConfigureServices()
    {
        await using var server = await Serve("""
            (service Counter (new Counter 1))
            (configure-services (lambda (services) (.AddSingleton<Plain> services)))
            """);
        Assert.NotNull(server.Services.GetRequiredService(Named("Plain")));
        Assert.Equal(1, CountOf(server.Services.GetRequiredService(Named("Counter"))));
    }
}
