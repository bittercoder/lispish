namespace Lispish;

// The checks of a form's shape that running it starts with, made without running it, for an editor to report.
public sealed partial class Evaluator
{
    /// <summary>
    /// The error that running a special form would raise for how it is written, or null. Nothing is evaluated.
    /// </summary>
    /// <param name="defined">The names that the program defines, which may be those of a part, such as then.</param>
    internal EvalException? ShapeError(List form, IReadOnlyCollection<string> defined)
    {
        if (form.IsEmpty || form.First is not Symbol { Package: null } head) return null;
        var env = DefinedBy(defined);

        // What the program may call instead of the form is left alone, as it may be written in another way.
        var called = Meaning(head, env, null, out var special);
        if (special is not null && called is null) return null;

        return Raised(() =>
        {
            special?.Check?.Invoke(new EvalContext(this, env), form);
            special?.CheckStatically?.Invoke(form, env);
            // Those that are macros of the core library, which have no descriptor to say it.
            switch (defined.Contains(head.Name) ? null : Unprefixed(head.Name))
            {
                // Macros are expanded when they are run, so these say nothing in a function that is never called.
                case "receive" when form.Count == 1:
                    throw Misshapen("receive: needs a pattern to wait for, or an after", form,
                        label: "there is nothing to wait for",
                        hint: "Give a pattern and its result, as in (receive (list :done x) x).");
                case "select" when form.Count == 1: throw NothingToWaitFor("select", "select needs at least one operation");
                case "define-async": CheckSignature(form, env); break;
            }
        });
    }

    /// <summary>The error that expanding a call of a macro would raise for how it is written, or null.</summary>
    /// <param name="scope">What the program defines, from <see cref="DefinedBy"/>.</param>
    internal static EvalException? ShapeError(SpecialForm macro, List call, Environment scope) =>
        Raised(() => MacroShape.Check(macro, call, scope));

    /// <summary>The error that running a defmacro would raise for the shape it declares, or null.</summary>
    internal static EvalException? DeclarationError(List form, IReadOnlyCollection<string> defined) =>
        Raised(() => MacroShapes.Read(form, defined.Contains("declare")));

    private static EvalException? Raised(Action check)
    {
        try
        {
            check();
            return null;
        }
        catch (EvalException error)
        {
            return error;
        }
    }

    /// <summary>A scope in which the names that a program defines are bound, as a check of its code sees them.</summary>
    internal Environment DefinedBy(IReadOnlyCollection<string> defined)
    {
        var env = new Environment(_global);
        foreach (var name in defined) env.Define(name, NilValue.Instance);
        return env;
    }

    // What (define (name parameter...) body...) would refuse of the function it makes.
    internal static void CheckSignature(List form, Environment env)
    {
        if (form.Count >= 2 && form[1] is List { IsEmpty: false } signature)
            MakeClosure((signature.First as Symbol)?.Name, signature.Rest, form.Rest.Rest, env, form.Position);
    }

    /// <summary>How few and how many arguments a function of the core library takes, or null if the name is not one.</summary>
    internal (int Required, int Most)? CoreArity(string name)
    {
        foreach (var (bound, value) in _core.Bindings())
            if (bound == name)
                return value switch
                {
                    ClosureValue closure => (closure.Required,
                        closure.TakesMore ? int.MaxValue : closure.Required + closure.OptionalCount),
                    // Such as first and count, whose methods all take the same number.
                    GenericFunction generic => (generic.Arity, generic.Arity),
                    _ => null
                };
        return null;
    }
}
