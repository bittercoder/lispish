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

        // Macros, as what follows these cannot be evaluated first: the clauses of an endpoint, or a type to register. An
        // error that a macro raises is shown at its call, which is the code that was written.
        evaluator.EvalAll(Macro("defendpoints", "name & clauses") + Macro("service", "type & options"));
    }

    private static string Macro(string name, string parameters) =>
        $"""
        (defmacro {name} ({parameters})
          (raise-error "{Message(name, "lispish-web")}"
                       :label "the browser cannot do this"))

        """;

    private static string Message(string name, string program) =>
        $"{name} is not available in the browser. Run this with {program} on your own machine";

    private static EvalException Error(string name, string program) => new(Message(name, program), default);

    /// <summary>What to add to an error about a file that is not there, which in a browser is any file.</summary>
    public static string? AboutFiles(Exception error)
    {
        var missing = error.Message.Contains("file not found", StringComparison.Ordinal)
            || error.Message.Contains("there is no file", StringComparison.Ordinal);
        for (var cause = error; cause is not null; cause = cause.InnerException)
            missing |= cause is FileNotFoundException or DirectoryNotFoundException;
        return missing
            ? "The browser has none of your files. Run this with lispish on your own machine to read them."
            : null;
    }
}
