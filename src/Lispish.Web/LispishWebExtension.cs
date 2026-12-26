namespace Lispish.Web;

/// <summary>
/// The web forms, as an extension: <c>defendpoints</c>, <c>service</c>, <c>serve</c>, <c>configure-services</c> and
/// <c>configure-app</c>. It keeps the hooks that its evaluator's program gave.
/// </summary>
public sealed class LispishWebExtension : ILispishExtension
{
    internal List<SExprBase> ServiceHooks { get; } = [];
    internal List<SExprBase> AppHooks { get; } = [];

    public string Name => "web";

    public void Register(ILispishRegistrar lispish)
    {
        // Wolverine compiles code against the endpoint classes, which it can't for ones that may be unloaded.
        lispish.DefaultAssemblyLoadContext = AssemblyLoadContextKind.Default;
        var host = lispish.Host;

        lispish.Function("configure-services", args => Hook(args, "configure-services", ServiceHooks), "f",
            "Has f called with the IServiceCollection before the server is built.");
        lispish.Function("configure-app", args => Hook(args, "configure-app", AppHooks), "f",
            "Has f called with the WebApplication once the endpoints are mapped.");
        lispish.Function("endpoint-name", args => new Symbol(EndpointName(args)), "verb route",
            "The name of the method that defendpoints makes for a verb and a route, such as Get_todos_id.");
        lispish.Function("serve", args => LispishWeb.Serve(host, args), "& options",
            "Serves the endpoints until the program is stopped, at :urls if they are given. :flows true adds the flow endpoints.");

        // Namespaces can only be imported from assemblies that are loaded.
        _ = new[]
        {
            typeof(Wolverine.Http.WolverineGetAttribute), typeof(Microsoft.AspNetCore.Http.Results),
            typeof(Microsoft.AspNetCore.Mvc.FromHeaderAttribute), typeof(Microsoft.AspNetCore.Http.TagsAttribute),
            typeof(Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions),
            typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute)
        };

        using var stream = typeof(LispishWebExtension).Assembly.GetManifestResourceStream("Lispish.Web.web.lsp")
            ?? throw new InvalidOperationException("The embedded resource Lispish.Web.web.lsp is missing");
        using var reader = new StreamReader(stream);
        lispish.Source("web.lsp", reader.ReadToEnd());
    }

    private static SExprBase Hook(IReadOnlyList<SExprBase> args, string name, List<SExprBase> hooks)
    {
        if (args[0] is not (ClosureValue or BuiltinFunction or GenericFunction))
            throw EvalException.BadArgument(name, 0, "a function", args[0],
                $"Give the function to run, as in ({name} (lambda (x) ...)).",
                message: $"{name}: expected a function, got {args[0].ToSyntax()}");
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
}
