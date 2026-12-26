namespace Lispish.Extension.Tests;

/// <summary>
/// An extension written with the public surface alone: functions, one that is awaited, a form, and Lispish of its own.
/// It counts the greetings it has given, which is state that belongs to the one evaluator it was added to.
/// </summary>
public sealed class Greetings : ILispishExtension, IDisposable
{
    private LispishHost? _host;

    public string Name => "greetings";

    public int Greeted { get; private set; }

    public bool Disposed { get; private set; }

    public void Register(LispishRegistrar lispish)
    {
        _host = lispish.Host;
        lispish.Function("greet", Greet, "name [greeting]", "Greets someone by name.");
        lispish.Function("greeted", _ => new IntValue(Greeted), "", "How many greetings have been given.");
        lispish.Function("greet-with", args => _host.Call(args[0], new StringValue(Said(args[1].ToSyntax()))),
            "f x", "Calls f with a greeting of x.");
        lispish.AsyncFunction("greet-later", async args =>
        {
            // Refused before the first wait, so the call that was written is shown.
            var greeting = Greet(args);
            await Task.Delay(1);
            return greeting;
        }, "name [greeting]", "Greets someone, without blocking the thread.");
        lispish.AsyncFunction("greet-eventually", async args =>
        {
            // Long enough that a busy machine still finds the task unfinished when the function returns it.
            await Task.Delay(50);
            return Greet(args);
        }, "name [greeting]", "Greets someone, once it has waited.");
        lispish.Function("greet-loudly", args => args[0] is StringValue { Value: "" }
                ? throw EvalException.BadValue("greet-loudly", 0, args[0], "greet-loudly: the name is empty",
                    "Empty name", "this name is empty", "Give a name, as in (greet-loudly \"Ada\").")
                : Greet(args),
            "name", "Greets someone, loudly.");
        lispish.Form(OtherForms.DefTwice);
        lispish.Source("greetings.lsp", """
            (defn greet-all
              "Greets each of the names."
              [names] (map greet names))
            (defmacro greeting-of [name] `(greet ~name))
            (defmacro greeting-each [[name names] & body]
              "Evaluates the body with name bound to a greeting of each of the names."
              (declare (shape [(:name name) names] & body))
              `(doseq [~name (greet-all ~names)] ~@body))
            """);
    }

    private StringValue Greet(IReadOnlyList<SExprBase> args)
    {
        if (args[0] is not StringValue name)
            throw EvalException.BadArgument("greet", 0, "a String", args[0], "Give the name in quotes, as in (greet \"Ada\").");
        var greeting = args.Count > 1 ? ((StringValue)args[1]).Value : "Hello";
        return new StringValue(Said($"{greeting}, {name.Value}"));
    }

    private string Said(string said)
    {
        Greeted++;
        return said;
    }

    public void Dispose() => Disposed = true;
}
