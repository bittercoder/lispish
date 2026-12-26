namespace Lispish;

// The checks of a form's shape that running it starts with, made without running it, for an editor to report.
public sealed partial class Evaluator
{
    /// <summary>
    /// The error that running a special form would raise for how it is written, or null. Nothing is evaluated.
    /// </summary>
    /// <param name="defined">The names that the program defines.</param>
    internal EvalException? ShapeError(List form, IReadOnlyCollection<string> defined) =>
        ShapeError(form, DefinedBy(defined), form is { IsEmpty: false, First: Symbol head } && defined.Contains(head.Name));

    /// <summary>The same, for many forms of one program.</summary>
    /// <param name="env">
    /// The names that the program defines, from <see cref="DefinedBy"/>, which may be those of a part, such as then.
    /// </param>
    /// <param name="own">Whether the program has something of its own by the name the form starts with.</param>
    internal EvalException? ShapeError(List form, Environment env, bool own)
    {
        if (form.IsEmpty || form.First is not Symbol { Package: null } head) return null;

        // What the program may call instead of the form is left alone, as it may be written in another way.
        var called = Meaning(head, env, null, out var special);
        if (special is not null && called is null) return null;

        return Raised(() =>
        {
            var context = new EvalContext(this, env);
            special?.Check?.Invoke(context, form);
            special?.CheckStatically?.Invoke(context, form);
            // Those that are macros of the core library, which have no descriptor to say it.
            switch (own ? null : Unprefixed(head.Name))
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

    /// <summary>
    /// What running a call with this many arguments says, where what it calls is defined by a form that is written out;
    /// null if the form is not one that can be told from. Nothing is defined or run.
    /// </summary>
    internal Diagnostic? ArityDiagnostic(List call, List definition)
    {
        if (definition is not { Count: >= 3, First: Symbol { Name: var kind } }) return null;
        var (given, at) = (call.Count - 1, call.Position);

        ClosureValue Function(string name, List parameters, List body) =>
            MakeClosure(name, parameters, body, _global, definition.Position) with { DefinedAt = parameters.Position };

        try
        {
            var error = (Unprefixed(kind), definition[1], definition[2]) switch
            {
                ("define" or "define-async", List { First: Symbol name } signature, _) => WrongArity(
                    Function(name.Name, signature.Rest, definition.Rest.Rest) with { DefinedAt = signature.Position },
                    given, at, call),
                ("define", Symbol name, List { Count: >= 3, First: Symbol { Name: "lambda" } } lambda)
                    when lambda[1] is List parameters =>
                    WrongArity(Function(name.Name, parameters, lambda.Rest.Rest), given, at, call),
                ("defmacro", Symbol name, List parameters) => WrongArity(
                    new MacroValue(name.Name, parameters, [], _global) { DefinedAt = parameters.Position },
                    given, at, call),
                ("defrecord", Symbol name, List fields) when fields.All(f => f is Symbol) => WrongArity(
                    new RecordType(name.Name, [.. fields.Select(f => ((Symbol)f).Name)], this), given,
                    definition.Position),
                ("defgeneric", Symbol name, List parameters) => WrongArity(
                    new GenericFunction(name.Name, parameters.Count)
                        { Parameters = parameters, DefinedAt = definition.Position },
                    given, at),
                _ => null
            };
            return error is null ? null : Placed(error.Diagnostic, at);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    /// <summary>The same, for a function of the core library, by its name.</summary>
    internal Diagnostic? CoreArityDiagnostic(List call, string name)
    {
        if (!_core.TryLookup(name, out var value)) return null;
        var error = value switch
        {
            ClosureValue closure => WrongArity(closure, call.Count - 1, call.Position, call),
            GenericFunction generic => WrongArity(generic, call.Count - 1, call.Position),
            _ => null
        };
        return error is null ? null : Placed(error.Diagnostic, call.Position);
    }

    // Some are placed where they are thrown from, which these are not.
    private static Diagnostic Placed(Diagnostic diagnostic, SourcePosition call) =>
        diagnostic.Primary is { At.IsKnown: false } primary
            ? diagnostic with { Primary = primary with { At = call } }
            : diagnostic;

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
