namespace Lispish.Web.Tests;

/// <summary>
/// Where a server with no addresses of its own listens: where ASP.NET Core is configured to, as by the variable that its
/// container image sets. The variables are the process's, so these run alone.
/// </summary>
[Collection(nameof(ConfiguredPortTests))]
public sealed class ConfiguredPortTests : IDisposable
{
    private const string Ports = "ASPNETCORE_HTTP_PORTS";
    private readonly string? _before = System.Environment.GetEnvironmentVariable(Ports);

    // Port 0 is any free one, on every address of the machine.
    public ConfiguredPortTests() => System.Environment.SetEnvironmentVariable(Ports, "0");

    public void Dispose() => System.Environment.SetEnvironmentVariable(Ports, _before);

    [Fact]
    public async Task A_server_given_no_addresses_listens_where_the_ports_say()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        await using var server = await LispishWeb.Start(evaluator, urls: null);
        Assert.Equal("[::]", server.BaseAddress.Host);
        Assert.NotEqual(5000, server.BaseAddress.Port);
    }

    [Fact]
    public async Task Addresses_that_are_given_replace_the_ports()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        await using var server = await LispishWeb.Start(evaluator, "http://127.0.0.1:0");
        Assert.Equal("127.0.0.1", server.BaseAddress.Host);
    }

    [Fact]
    public void Flow_endpoints_are_refused_on_a_configured_address_that_is_not_loopback()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(serve :flows true)"));
        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("not on http://*:0. Set AllowRemote (:flows-remote true)", shown);
        Assert.Contains("No :urls was given", shown);
        Assert.Contains("1 │ (serve :flows true)", shown);
    }
}

[CollectionDefinition(nameof(ConfiguredPortTests), DisableParallelization = true)]
public sealed class ConfiguredPortCollection;
