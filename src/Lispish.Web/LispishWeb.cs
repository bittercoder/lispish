using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using JasperFx.CodeGeneration;
using JasperFx.CodeGeneration.Model;
using Lispish;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Wolverine;
using Wolverine.Http;

namespace Lispish.Web;

/// <summary>Web support for Lispish: endpoints defined in .lsp files, served by ASP.NET Core and Wolverine.</summary>
public static class LispishWeb
{
    private sealed class State
    {
        public readonly List<SExprBase> ServiceHooks = [];
        public readonly List<SExprBase> AppHooks = [];
    }

    private static readonly ConditionalWeakTable<Evaluator, State> States = new();

    // The category of the log of Lispish errors in endpoints.
    private const string ErrorLog = "Lispish.Web.Errors";

    /// <summary>An evaluator that also has the web forms, such as <c>defendpoints</c>, <c>serve</c> and the hooks.</summary>
    public static Evaluator NewEvaluator()
    {
        // Wolverine compiles code against the endpoint classes, which it can't for ones that may be unloaded.
        var evaluator = new Evaluator { DefaultAssemblyLoadContext = AssemblyLoadContextKind.Default };
        var state = States.GetOrCreateValue(evaluator);

        // (configure-services (lambda (services) ...)) is run with the IServiceCollection before the server is built.
        evaluator.DefineInCore("configure-services", args => Hook(args, "configure-services", state.ServiceHooks));
        // (configure-app (lambda (app) ...)) is run with the WebApplication, after Wolverine's endpoints are mapped.
        evaluator.DefineInCore("configure-app", args => Hook(args, "configure-app", state.AppHooks));
        evaluator.DefineInCore("endpoint-name", args => new Symbol(EndpointName(args)));
        // (serve [:urls "http://localhost:5000"]) serves until the program is stopped.
        evaluator.DefineInCore("serve", args => Serve(evaluator, args));

        // Namespaces can only be imported from assemblies that are loaded.
        _ = new[]
        {
            typeof(WolverineGetAttribute), typeof(Microsoft.AspNetCore.Http.Results),
            typeof(Microsoft.AspNetCore.Mvc.FromHeaderAttribute), typeof(Microsoft.AspNetCore.Http.TagsAttribute), typeof(ServiceCollectionServiceExtensions),
            typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute)
        };

        using var stream = typeof(LispishWeb).Assembly.GetManifestResourceStream("Lispish.Web.web.lsp")
            ?? throw new InvalidOperationException("The embedded resource Lispish.Web.web.lsp is missing");
        using var reader = new StreamReader(stream);
        // Its positions are kept but not shown, as those of the core library are, so that an error in it is reported
        // where the program called it.
        var source = reader.ReadToEnd();
        var file = SourcePosition.InternEmbedded(EmbeddedSources.Scheme + "/web.lsp", source);
        // The web forms are part of the language here, so they are evaluated where its own are.
        foreach (var form in Parser.ParseAll(source, file, 0)) evaluator.EvalInCore(form);
        return evaluator;
    }

    private static SExprBase Hook(IReadOnlyList<SExprBase> args, string name, List<SExprBase> hooks)
    {
        if (args.Count != 1) throw new EvalException($"{name} expects a function", default);
        if (args[0] is not (ClosureValue or BuiltinFunction or GenericFunction))
            throw EvalException.Blaming($"{name}: expected a function, got {args[0].ToSyntax()}",
                new Blame(0, name, "a function", args[0])
                {
                    Hint = $"Give the function to run, as in ({name} (lambda (x) ...))."
                });
        hooks.Add(args[0]);
        return NilValue.Instance;
    }

    // get /todos/{id} is Get_todos_id, which names the method (and so the operation, in OpenAPI).
    private static string EndpointName(IReadOnlyList<SExprBase> args)
    {
        if (args is not [Symbol verb, StringValue route])
            throw new EvalException("endpoint-name expects (endpoint-name verb route)", default);
        var words = System.Text.RegularExpressions.Regex.Replace(route.Value, "[^A-Za-z0-9]+", "_").Trim('_');
        return $"{char.ToUpperInvariant(verb.Name[0])}{verb.Name[1..]}_{words}".TrimEnd('_');
    }

    private static WebApplicationOptions HostOptions() =>
        new() { ApplicationName = "lispish-web", ContentRootPath = Directory.GetCurrentDirectory() };

    // Where ASP.NET Core listens when it is given no addresses: those configured, or its ports (ASPNETCORE_HTTP_PORTS,
    // which its container images set) on every address of the machine, or port 5000 on localhost.
    private static string ConfiguredUrls()
    {
        using var configuration = WebApplication.CreateBuilder(HostOptions()).Configuration;
        if (configuration["urls"] is { Length: > 0 } urls)
        {
            if (Parts(urls).All(IsUrl)) return urls;
            var setting = Setting(configuration, "urls");
            throw Refusal($"serve: {setting} is \"{urls}\", which is not a URL", "Not a URL", $"{setting} is \"{urls}\"",
                $"Set {setting} to a scheme, a host and a port, such as http://localhost:5000, or write (serve :urls \"http://localhost:5000\").");
        }

        var addresses = new List<string>();
        foreach (var scheme in new[] { "http", "https" })
        {
            var written = configuration[scheme + "_ports"] ?? "";
            foreach (var port in Parts(written))
            {
                if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > IPEndPoint.MaxPort)
                {
                    var setting = Setting(configuration, scheme + "_ports");
                    throw Refusal($"serve: {setting} is \"{written}\", which is not a port number", "Not a port number",
                        $"{setting} is \"{written}\"",
                        $"Set {setting} to a number from 0 to 65535, such as 8080, or several with ; between them, or write (serve :urls \"http://localhost:5000\").");
                }

                addresses.Add($"{scheme}://*:{number}");
            }
        }

        return addresses.Count > 0 ? string.Join(';', addresses) : "http://localhost:5000";
    }

    private static string[] Parts(string list) => list.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // The environment variable that a setting came from, where one did.
    private static string Setting(ConfigurationManager configuration, string key) =>
        new[] { "ASPNETCORE_", "DOTNET_" }.Select(prefix => prefix + key.ToUpperInvariant())
            .FirstOrDefault(name => System.Environment.GetEnvironmentVariable(name) == configuration[key])
        ?? $"the {key} setting";

    // A wrong port is otherwise taken as part of the host's name, and port 80 is listened on.
    private static bool IsUrl(string url)
    {
        try
        {
            var address = BindingAddress.Parse(url);
            return address.Scheme is "http" or "https"
                && (address.IsUnixPipe || address.IsNamedPipe
                    || address.Port is >= 0 and <= IPEndPoint.MaxPort && (address.Host.StartsWith('[') || !address.Host.Contains(':')));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static EvalException Refusal(string message, string title, string label, string hint, string? text = null) =>
        new(message, default)
        {
            Explain = _ => new Diagnostic(title) { Primary = new Label(default, label), Text = text, Hint = hint }
        };

    /// <summary>
    /// Starts serving the endpoints that the evaluator has defined, and the flow endpoints if <paramref name="flows"/> is
    /// given. With null for <paramref name="urls"/>, ASP.NET Core's configuration says where.
    /// </summary>
    public static async Task<RunningServer> Start(
        Evaluator evaluator, string? urls = "http://127.0.0.1:0", TextWriter? errors = null, FlowEndpointOptions? flows = null)
    {
        var listening = urls ?? ConfiguredUrls();
        if (flows is not null) FlowEndpoints.CheckAddresses(listening, flows);
        var state = States.TryGetValue(evaluator, out var found) ? found : new State();
        var assemblies = evaluator.CurrentAssemblies().ToArray();

        var builder = WebApplication.CreateBuilder(HostOptions());
        if (urls is not null) builder.WebHost.UseUrls(urls);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddFilter("Wolverine.Configuration.HandlerDiscovery", LogLevel.Error);
        // The console has the report already, written to be read. The log of it is for the program's other loggers.
        builder.Logging.AddFilter<ConsoleLoggerProvider>(ErrorLog, LogLevel.None);
        builder.Host.UseWolverine(options =>
        {
            foreach (var assembly in assemblies) options.Discovery.IncludeAssembly(assembly);
            // The endpoints are made while the program runs, so their adapters can only be made then too.
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Dynamic;
            // A service made by a factory, as (service Type (lambda ...)) does, can only be asked of the container.
            options.ServiceLocationPolicy = ServiceLocationPolicy.AlwaysAllowed;
        });
        builder.Services.AddWolverineHttp();
        foreach (var hook in state.ServiceHooks) evaluator.Call(hook, Evaluator.FromDotNet(builder.Services));

        var app = builder.Build();
        // An error from Lispish is shown with its source, for whoever is running the server, and answered here with a
        // 500. It is logged here too, as thrown on the server would log it to the console with a .NET stack trace.
        // Other exceptions are left to it.
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(ErrorLog);
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (EvalException e)
            {
                await (errors ?? Console.Error).WriteLineAsync(DiagnosticRenderer.Render(e, errors is null && DiagnosticRenderer.ColorsStandardError));
                log.LogError(e, "{Method} {Path} failed\n{Report}", context.Request.Method, context.Request.Path.Value,
                    DiagnosticRenderer.Render(e));
                // Part of another answer is on its way, so cutting it off is all that says it is not the whole of it.
                if (context.Response.HasStarted) context.Abort();
                else
                {
                    context.Response.Clear();
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                }
            }
        });
        // What is asked of the container comes from the request's scope, so endpoints see what middleware did.
        app.MapWolverineEndpoints(http => http.ServiceProviderSource = ServiceProviderSource.FromHttpContextRequestServices);
        FlowEndpoints? flowEndpoints = null;
        if (flows is not null)
        {
            flowEndpoints = new FlowEndpoints(evaluator, flows, app.Lifetime.ApplicationStopping);
            flowEndpoints.Map(app);
        }

        foreach (var hook in state.AppHooks) evaluator.Call(hook, Evaluator.FromDotNet(app));
        await app.StartAsync();
        var server = new RunningServer(app, flowEndpoints);
        // Kestrel:Endpoints settings, and the program's hooks, can listen elsewhere than the addresses checked above.
        if (flows is { AllowRemote: false } && server.Addresses.FirstOrDefault(FlowEndpoints.IsOpen) is { } open)
        {
            await server.DisposeAsync();
            throw new OpenAddressException(open);
        }

        return server;
    }

    private sealed class OpenAddressException(string address) : InvalidOperationException(FlowEndpoints.OnLoopbackOnly(address))
    {
        public string Address => address;
    }

    private static string FlowsOpenOn(string address) =>
        $"serve: the flow endpoints are only served on loopback, not on {address}";

    // Kestrel would otherwise find this out as it starts, on a thread and in words of its own.
    private static string CheckedUrls(StringValue written, int argument)
    {
        foreach (var url in Parts(written.Value))
        {
            if (IsUrl(url)) continue;
            throw EvalException.Blaming($"serve: {written.ToSyntax()} is not a URL", new Blame(argument, "serve", "URL", written)
            {
                Fault = ("Not a URL", $"{written.ToSyntax()} is not an address to listen on"),
                Hint = "Write a scheme, a host and a port, as in (serve :urls \"http://localhost:5000\")."
            });
        }

        return written.Value;
    }

    private static SExprBase Serve(Evaluator evaluator, IReadOnlyList<SExprBase> args)
    {
        string? urls = null;
        int urlsAt = 0, tokenAt = 0;
        var usage = "serve expects (serve [:urls \"http://localhost:5000\"] [:flows true] [:flows-token \"secret\"] [:flows-control true] [:flows-remote true])";
        var flows = false;
        string? token = null;
        bool control = false, remote = false;
        for (var i = 0; i < args.Count; i += 2)
        {
            if (args[i] is not KeywordValue key || i + 1 >= args.Count) throw new EvalException(usage, default);
            switch ((key.Name, args[i + 1]))
            {
                case ("urls", StringValue value): (urls, urlsAt) = (CheckedUrls(value, i + 1), i + 1); break;
                case ("flows", BooleanValue on): flows = on.Value; break;
                case ("flows-token", StringValue value): (token, tokenAt) = (value.Value, i + 1); break;
                case ("flows-control", BooleanValue on): control = on.Value; break;
                case ("flows-remote", BooleanValue on): remote = on.Value; break;
                default: throw new EvalException(usage, default);
            }
        }

        if (!flows && (token is not null || control || remote)) throw new EvalException("the :flows-... options need :flows true", default);
        var options = flows ? new FlowEndpointOptions { Token = token, AllowControl = control, AllowRemote = remote } : null;
        // Checked here so that a refusal is a Lispish error, shown against the call, rather than a crash.
        if (token is not null && string.IsNullOrWhiteSpace(token))
            throw EvalException.Blaming("serve: the :flows-token is empty, which would leave the flow endpoints open",
                new Blame(tokenAt, "serve", "a secret", new StringValue(token))
                {
                    Fault = ("Empty token", "this token is empty"),
                    Hint = "Give a secret, as in (serve :flows true :flows-token \"a-long-secret\"), or leave :flows-token out."
                });
        const string why = "The flow endpoints show the inside of the program, so they are only served on loopback.";
        const string elsewhere = "add :flows-remote true to serve them there, with :flows-token to ask for a secret";
        if (flows && !remote && Parts(urls ?? ConfiguredUrls()).FirstOrDefault(FlowEndpoints.IsOpen) is { } open)
        {
            if (urls is not null)
                throw EvalException.Blaming(FlowsOpenOn(open), new Blame(urlsAt, "serve", "a loopback URL", new StringValue(urls))
                {
                    Fault = ("Flows on an open address", $"other machines can reach {open}"),
                    Hint = $"{why} Write a loopback address, such as \"http://localhost:5000\", or {elsewhere}."
                });
            throw Refusal(FlowsOpenOn(open), "Flows on an open address", $"with no :urls, this listens on {open}, as configured",
                $"Write (serve :urls \"http://localhost:5000\" :flows true), or {elsewhere}.", why);
        }

        RunningServer server;
        try
        {
            server = Start(evaluator, urls, flows: options).GetAwaiter().GetResult();
        }
        catch (OpenAddressException e)
        {
            throw Refusal(FlowsOpenOn(e.Address), "Flows on an open address", $"the server's configuration listens on {e.Address}",
                $"Point the Kestrel:Endpoints setting at localhost or remove it, or {elsewhere}.", why);
        }

        Console.WriteLine($"Listening on {string.Join(", ", server.Addresses)}. Press Ctrl+C to stop.");
        server.WaitForShutdown();
        return NilValue.Instance;
    }
}

/// <summary>A server that is listening.</summary>
public sealed class RunningServer(WebApplication app, FlowEndpoints? flows = null) : IAsyncDisposable
{
    public IReadOnlyList<string> Addresses { get; } =
        [.. app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses];

    public Uri BaseAddress => new(Addresses[0]);
    public IServiceProvider Services => app.Services;

    /// <summary>How many streams of flow events are open.</summary>
    public int FlowSubscriptions => flows?.Subscriptions ?? 0;

    /// <summary>Blocks until the program is told to stop, as by Ctrl+C.</summary>
    public void WaitForShutdown() => app.WaitForShutdown();

    public async ValueTask DisposeAsync()
    {
        await app.StopAsync();
        await app.DisposeAsync();
    }
}
