using System.Runtime.CompilerServices;
using JasperFx.CodeGeneration;
using JasperFx.CodeGeneration.Model;
using Lispish;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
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
        if (configuration["urls"] is { Length: > 0 } urls) return urls;
        var ports = new[] { "http", "https" }.SelectMany(scheme =>
            (configuration[scheme + "_ports"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(port => $"{scheme}://*:{port}")).ToArray();
        return ports.Length > 0 ? string.Join(';', ports) : "http://localhost:5000";
    }

    /// <summary>
    /// Starts serving the endpoints that the evaluator has defined, and the flow endpoints if <paramref name="flows"/> is
    /// given. With null for <paramref name="urls"/>, ASP.NET Core's configuration says where.
    /// </summary>
    public static async Task<RunningServer> Start(
        Evaluator evaluator, string? urls = "http://127.0.0.1:0", TextWriter? errors = null, FlowEndpointOptions? flows = null)
    {
        if (flows is not null) FlowEndpoints.CheckAddresses(urls ?? ConfiguredUrls(), flows);
        var state = States.TryGetValue(evaluator, out var found) ? found : new State();
        var assemblies = evaluator.CurrentAssemblies().ToArray();

        var builder = WebApplication.CreateBuilder(HostOptions());
        if (urls is not null) builder.WebHost.UseUrls(urls);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddFilter("Wolverine.Configuration.HandlerDiscovery", LogLevel.Error);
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
        // An error from Lispish is shown with its source, for whoever is running the server, and then goes on as usual.
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (EvalException e)
            {
                await (errors ?? Console.Error).WriteLineAsync(DiagnosticRenderer.Render(e, errors is null && DiagnosticRenderer.ColorsStandardError));
                throw;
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
        return new RunningServer(app, flowEndpoints);
    }

    // Kestrel would otherwise find this out as it starts, on a thread and in words of its own.
    private static string CheckedUrls(StringValue written, int argument)
    {
        foreach (var url in written.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (BindingAddress.Parse(url).Scheme is "http" or "https") continue;
            }
            catch (FormatException)
            {
            }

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
        var usage = "serve expects (serve [:urls \"http://localhost:5000\"] [:flows true] [:flows-token \"secret\"] [:flows-control true] [:flows-remote true])";
        var flows = false;
        string? token = null;
        bool control = false, remote = false;
        for (var i = 0; i < args.Count; i += 2)
        {
            if (args[i] is not KeywordValue key || i + 1 >= args.Count) throw new EvalException(usage, default);
            switch ((key.Name, args[i + 1]))
            {
                case ("urls", StringValue value): urls = CheckedUrls(value, i + 1); break;
                case ("flows", BooleanValue on): flows = on.Value; break;
                case ("flows-token", StringValue value): token = value.Value; break;
                case ("flows-control", BooleanValue on): control = on.Value; break;
                case ("flows-remote", BooleanValue on): remote = on.Value; break;
                default: throw new EvalException(usage, default);
            }
        }

        if (!flows && (token is not null || control || remote)) throw new EvalException("the :flows-... options need :flows true", default);
        var options = flows ? new FlowEndpointOptions { Token = token, AllowControl = control, AllowRemote = remote } : null;
        // Checked here so that a refusal is a Lispish error, shown against the call, rather than a crash.
        if (options is not null)
        {
            try
            {
                FlowEndpoints.CheckAddresses(urls ?? ConfiguredUrls(), options);
            }
            catch (InvalidOperationException e)
            {
                // An address that was not written is otherwise a puzzle.
                var from = urls is null
                    ? " No :urls was given, so this is the address that ASP.NET Core is configured with, as by ASPNETCORE_HTTP_PORTS."
                    : "";
                throw new EvalException(e.Message + from, default);
            }
        }

        var server = Start(evaluator, urls, flows: options).GetAwaiter().GetResult();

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
