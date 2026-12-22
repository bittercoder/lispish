namespace Lispish.Playground;

// NuGet packages are restored by the .NET SDK, and web applications listen on a port, neither of which a browser can do.
// The names are defined so that using them says that, rather than failing somewhere inside or being unknown.
internal static class Unavailable
{
    public static void In(Evaluator evaluator)
    {
        evaluator.Define("package", _ => throw Error("package", "lispish"));
        foreach (var name in new[] { "serve", "configure-services", "configure-app" })
            evaluator.Define(name, _ => throw Error(name, "lispish-web"));

        // Macros, as what follows these cannot be evaluated first: the clauses of an endpoint, or a type to register.
        evaluator.Define("defendpoints-unavailable", _ => throw Error("defendpoints", "lispish-web"));
        evaluator.EvalAll("(defmacro defendpoints (name & clauses) (defendpoints-unavailable))");
        evaluator.Define("service-unavailable", _ => throw Error("service", "lispish-web"));
        evaluator.EvalAll("(defmacro service (type & options) (service-unavailable))");
    }

    private static EvalException Error(string name, string program) => new(
        $"{name} is not available in the browser. Run this with {program} on your own machine", default);
}
