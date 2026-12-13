namespace Lispish.Playground;

// NuGet packages are restored by the .NET SDK, and web applications listen on a port, neither of which a browser can do.
// The names are defined so that using them says that, rather than failing somewhere inside or being unknown.
internal static class Unavailable
{
    public static void In(Evaluator evaluator)
    {
        foreach (var name in new[] { "package", "serve", "configure-services", "configure-app" })
            evaluator.Define(name, _ => throw Error(name));

        // A macro, as the clauses of an endpoint are not expressions that could be evaluated first.
        evaluator.Define("defendpoints-unavailable", _ => throw Error("defendpoints"));
        evaluator.EvalAll("(defmacro defendpoints (name & clauses) (defendpoints-unavailable))");
    }

    private static EvalException Error(string name) => new(
        $"{name} is not available in the browser. Run this with lispish on your own machine", default);
}
