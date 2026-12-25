using System.Net;
using Microsoft.AspNetCore.Builder;

namespace Lispish.Web.Tests;

/// <summary>
/// Where a server listens when ASP.NET Core's configuration says, as by the variable that its container image sets. The
/// variables are the process's, so these run alone. The error cases of Lispish.Tests can't load the web forms, so the
/// whole of what each error says is here.
/// </summary>
[Collection(nameof(ConfiguredAddressTests))]
public sealed class ConfiguredAddressTests : IDisposable
{
    private const string Ports = "ASPNETCORE_HTTP_PORTS";
    private const string Urls = "ASPNETCORE_URLS";
    private const string Endpoint = "Kestrel__Endpoints__Http__Url";

    private readonly Dictionary<string, string?> _before =
        new[] { Ports, Urls, Endpoint }.ToDictionary(name => name, System.Environment.GetEnvironmentVariable);

    // Port 0 is any free one, on every address of the machine.
    public ConfiguredAddressTests()
    {
        Set(Ports, "0");
        Set(Urls, null);
        Set(Endpoint, null);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _before) Set(name, value);
    }

    private static void Set(string name, string? value) => System.Environment.SetEnvironmentVariable(name, value);

    private static EvalException Refused(string program)
    {
        using var evaluator = LispishWeb.NewEvaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(program));
    }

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

    private const string Why = "The flow endpoints show the inside of the program, so they are only served on loopback.";
    private const string Elsewhere = "add :flows-remote true to serve them there, with :flows-token to ask for a secret";

    private static string Shown(params string[] lines) => string.Join('\n', lines);

    // What is said of a whole call, with nothing else in the program.
    private static string OfCall(string title, string call, string label, params string[] after) => Shown(
    [
        $"error: {title}",
        "  ┌─ input:1:1",
        "  │",
        $"1 │ {call}",
        $"  │ {new string('^', call.Length)} {label}",
        "",
        .. after
    ]);

    private static void Says(string program, string detail, string shown)
    {
        var error = Refused(program);
        Assert.Equal(detail, error.Detail);
        Assert.Equal(shown, DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("localhost:5000")]
    [InlineData("http://localhost:abc")]
    [InlineData("ftp://localhost:21")]
    public void A_configured_URL_that_is_wrong_is_refused_by_the_name_of_its_setting(string url)
    {
        Set(Urls, url);
        Says("(serve)", $"serve: ASPNETCORE_URLS is \"{url}\", which is not a URL",
            OfCall("Not a URL", "(serve)", $"ASPNETCORE_URLS is \"{url}\"",
                "Set ASPNETCORE_URLS to a scheme, a host and a port, such as http://localhost:5000, or write (serve :urls \"http://localhost:5000\")."));
    }

    [Theory]
    [InlineData("80a")]
    [InlineData("8080;70000")]
    public void A_configured_port_that_is_wrong_is_refused_by_the_name_of_its_setting(string ports)
    {
        Set(Ports, ports);
        Says("(serve)", $"serve: ASPNETCORE_HTTP_PORTS is \"{ports}\", which is not a port number",
            OfCall("Not a port number", "(serve)", $"ASPNETCORE_HTTP_PORTS is \"{ports}\"",
                "Set ASPNETCORE_HTTP_PORTS to a number from 0 to 65535, such as 8080, or several with ; between them, or write (serve :urls \"http://localhost:5000\")."));
    }

    [Theory]
    [InlineData("http://localhost:abc")]
    [InlineData("http://localhost:70000")]
    public void A_written_address_with_a_wrong_port_is_refused(string url) =>
        Says($"(serve :urls \"{url}\")", $"serve: \"{url}\" is not a URL", Shown(
            "error: Not a URL",
            "  ┌─ input:1:14",
            "  │",
            $"1 │ (serve :urls \"{url}\")",
            $"  │              {new string('^', url.Length + 2)} \"{url}\" is not an address to listen on",
            "",
            "Write a scheme, a host and a port, as in (serve :urls \"http://localhost:5000\")."));

    [Fact]
    public void Flow_endpoints_are_refused_on_a_written_address_that_is_not_loopback() =>
        Says("(serve :urls \"http://*:0\" :flows true)", "serve: the flow endpoints are only served on loopback, not on http://*:0", Shown(
            "error: Flows on an open address",
            "  ┌─ input:1:14",
            "  │",
            "1 │ (serve :urls \"http://*:0\" :flows true)",
            "  │              ^^^^^^^^^^^^ other machines can reach http://*:0",
            "",
            $"{Why} Write a loopback address, such as \"http://localhost:5000\", or {Elsewhere}."));

    [Fact]
    public void Flow_endpoints_are_refused_on_a_configured_address_that_is_not_loopback() =>
        Says("(serve :flows true)", "serve: the flow endpoints are only served on loopback, not on http://*:0",
            OfCall("Flows on an open address", "(serve :flows true)", "with no :urls, this listens on http://*:0, as configured",
                Why, "", $"Write (serve :urls \"http://localhost:5000\" :flows true), or {Elsewhere}."));

    [Fact]
    public void An_empty_token_is_not_blamed_on_the_address() =>
        Says("(serve :flows true :flows-token \"\")", "serve: the :flows-token is empty, which would leave the flow endpoints open", Shown(
            "error: Empty token",
            "  ┌─ input:1:33",
            "  │",
            "1 │ (serve :flows true :flows-token \"\")",
            "  │                                 ^^ this token is empty",
            "",
            "Give a secret, as in (serve :flows true :flows-token \"a-long-secret\"), or leave :flows-token out."));

    // The port that was bound is any free one.
    [Fact]
    public void Serve_refuses_flows_where_Kestrels_setting_opens_them()
    {
        Set(Endpoint, "http://0.0.0.0:0");
        var error = Refused("(serve :urls \"http://127.0.0.1:0\" :flows true)");
        var port = System.Text.RegularExpressions.Regex.Match(error.Detail, @"\d+$").Value;
        Assert.Equal($"serve: the flow endpoints are only served on loopback, not on http://0.0.0.0:{port}", error.Detail);
        Assert.Equal(
            OfCall("Flows on an open address", "(serve :urls \"http://127.0.0.1:0\" :flows true)",
                $"the server's configuration listens on http://0.0.0.0:{port}",
                Why, "", $"Point the Kestrel:Endpoints setting at localhost or remove it, or {Elsewhere}."),
            DiagnosticRenderer.Render(error));
    }

    // Kestrel's own setting takes the place of the addresses that were checked.
    [Fact]
    public async Task Flow_endpoints_are_not_served_where_Kestrels_setting_opens_them()
    {
        Set(Endpoint, "http://0.0.0.0:0");
        using var evaluator = LispishWeb.NewEvaluator();
        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => LispishWeb.Start(evaluator, "http://127.0.0.1:0", flows: new FlowEndpointOptions()));
        Assert.Contains("only served on loopback, not on http://0.0.0.0:", error.Message);
    }

    [Fact]
    public async Task A_connection_from_another_machine_gets_no_flows()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll("(configure-app (lambda (app) (Lispish.Web.Tests.FromAfar:Add app)))");
        await using var server = await LispishWeb.Start(evaluator, "http://127.0.0.1:0", flows: new FlowEndpointOptions());
        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        var response = await client.GetAsync("/_lispish/flows", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("""{"error":"the connection is not from loopback"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}

/// <summary>Makes every request look as if it came from another machine.</summary>
public static class FromAfar
{
    public static void Add(WebApplication app) => app.Use((context, next) =>
    {
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3");
        return next(context);
    });
}

[CollectionDefinition(nameof(ConfiguredAddressTests), DisableParallelization = true)]
public sealed class ConfiguredAddressCollection;
