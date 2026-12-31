namespace Lispish;

// The checks of a form's shape that running it starts with, made without running it, for an editor to report.
public sealed partial class Evaluator
{
    /// <summary>
    /// The error that running a special form would raise for how it is written, or null. Nothing is evaluated.
    /// </summary>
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
            // The old names that are macros have no descriptor to refuse them.
            if (!own && OldForms.IsOldHead(head.Name)) OldForms.RefuseHead(form, context);
            // Those that are macros of the core library, which have no descriptor to say it.
            switch (own ? null : Unprefixed(head.Name))
            {
                case "defunion":
                    foreach (var part in form.Rest)
                        if (part is List { IsEmpty: false, First: KeywordValue { Name: "members" } } members)
                            CheckMembers("defunion", members.Rest);
                        else if (env.TryLookup("%union-check-clause", out var clause))
                            Invoke(clause, [part], form.Position, form);
                    break;
                // Its clauses are checked by the functions that expanding it starts with, which run nothing of the program's.
                case "defserver" or "defendpoints" when Unprefixed(head.Name) is { } macro:
                    CheckNamesBound(macro, form);
                    CheckClauses(macro, form, env);
                    break;
                // Macros are expanded when they are run, so these say nothing in a function that is never called.
                case "receive" when form.Count == 1:
                    throw Misshapen("receive: needs a pattern to wait for, or an after", form,
                        label: "there is nothing to wait for",
                        hint: "Give a pattern and its result, as in (receive (list :done x) x).");
                case "select" when form.Count == 1: throw NothingToWaitFor("select", "select needs at least one operation");
                case "define-async":
                    CheckSignature(form, env);
                    break;
                case { } word: CheckNamesBound(word, form); break;
            }
        });
    }

    private void CheckClauses(string macro, List form, Environment env)
    {
        var check = macro == "defserver" ? "%server-check-clause" : "%check-endpoint-words";
        // The web forms may not be loaded, and then the macro is nothing of ours.
        if (!env.TryLookup(check, out var function)) return;
        if (form.Count < 2) return;
        foreach (var clause in form.Rest.Rest) Invoke(function, [clause], form.Position, form);
    }

    // Whether the macro is the library's own of an old name, not something of a program's that shares it.
    private bool IsReplacedMacro(MacroValue macro) =>
        OldForms.IsOldHead(macro.Name) && _core.TryLookup(macro.Name, out var own) && ReferenceEquals(own, macro);

    // The names that the library's macros bind without a shape to say so, which only expanding them would refuse.
    private static void CheckNamesBound(string macro, List form)
    {
        switch (macro)
        {
            case "fstr": CheckEach(form); break;
            case "$":
                var culture = false;
                foreach (var option in form.Rest)
                {
                    if (!culture && option is List { Count: 2, First: Symbol } pair) BindingList.Of(pair, macro);
                    culture = option is KeywordValue { Name: "culture" };
                }
                break;
            case "defpattern" when form.Count > 2: BindingList.Of(form[2], macro); break;
            case "select":
                foreach (var clause in form.Rest)
                    if (clause is List { Count: > 2 } tested && tested.First is not KeywordValue)
                        BindingList.Of(tested.Rest.First, macro);
                break;
            case "defserver" or "defendpoints":
                var (word, at) = macro == "defserver" ? ("init", 1) : ((string?)null, 2);
                foreach (var clause in form.Rest)
                    if (clause is List list && list.Count > at && list.First is Symbol head && (word is null || head.Name == word))
                        BindingList.Of(list[at], macro);
                break;
        }

        static void CheckEach(List part)
        {
            foreach (var inner in part.OfType<List>())
            {
                if (inner is { Count: > 1, First: KeywordValue { Name: "each" } }) BindingList.Of(inner.Rest.First, "fstr :each");
                CheckEach(inner);
            }
        }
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
    /// What running a call of the wrong number of arguments says of a function of the core library; null if it cannot be
    /// told without running it.
    /// </summary>
    internal Diagnostic? CoreArityDiagnostic(List call, string name, Environment? session = null)
    {
        if (!(session ?? _core).TryLookup(name, out var value)) return null;
        var error = value switch
        {
            ClosureValue closure => WrongArity(closure, call.Count - 1, call.Position, call),
            GenericFunction generic => WrongArity(generic, call.Count - 1, call.Position),
            _ => null
        };
        return error is null ? null : Placed(error.Diagnostic, call.Position);
    }

    // What (define (name parameter...) body...) would refuse of the function it makes.
    internal void CheckSignature(List form, Environment env)
    {
        if (form.Count >= 2 && form[1] is List { IsEmpty: false } signature)
            MakeClosure((signature.First as Symbol)?.Name, signature.Rest, form.Rest.Rest, env, form.Position, running: false);
    }

    /// <summary>How few and how many arguments a function of the core library takes, or null if the name is not one.</summary>
    internal (int Required, int Most)? CoreArity(string name, Environment? session = null)
    {
        if (!(session ?? _core).TryLookup(name, out var value)) return null;
        return value switch
        {
            ClosureValue closure => (closure.Required,
                closure.TakesMore ? int.MaxValue : closure.Required + closure.OptionalCount),
            // Such as first and count, whose methods all take the same number.
            GenericFunction generic => (generic.Arity, generic.Arity),
            _ => null
        };
    }
}
