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
    /// <param name="unions">The unions of records that the text has defined above, to which a defunion adds its own.</param>
    internal EvalException? ShapeError(List form, Environment env, bool own, NotedUnions? unions = null)
    {
        if (form.IsEmpty || form.First is not Symbol { Package: null } head) return null;

        // What the program may call instead of the form is left alone, as it may be written in another way.
        var called = Meaning(head, env, null, out var special);
        if (special is not null && called is null) return null;

        return Raised(() =>
        {
            var outer = _notedUnions;
            _notedUnions = unions ?? outer;
            try
            {
                Check();
            }
            finally
            {
                _notedUnions = outer;
            }
        });

        void Check()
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
                    CheckUnion(form, env, unions);
                    foreach (var part in form.Rest)
                        if (part is List { IsEmpty: false, First: KeywordValue { Name: "members" } } members)
                            CheckMembers("defunion", members.Rest);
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
        }
    }

    // What the unions above this one in a text define, which running it would know of by their records.
    [ThreadStatic] private static NotedUnions? _notedUnions;

    internal sealed class NotedUnions
    {
        /// <summary>Whether the form being checked is one that the text runs as it loads.</summary>
        public bool AtTop { get; set; }

        public Dictionary<string, string> Cases { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Generic { get; } = new(StringComparer.Ordinal);
    }

    // Whether a union above the form being checked is declared with type variables, whatever case its name starts with.
    internal static bool IsNotedGeneric(string name) => _notedUnions?.Generic.Contains(name) == true;

    // Set while a check expands a macro, which may be on the evaluator that a session runs on, so must leave no mark.
    [ThreadStatic] private static bool _checking;

    // Expanding defunion runs only the library's own code, which refuses what running would. What it expands to is read
    // as running reads it.
    private void CheckUnion(List form, Environment env, NotedUnions? unions)
    {
        if (!env.TryLookup("defunion", out var value) || value is not MacroValue macro) return;
        var outer = _notedUnions;
        (_notedUnions, _checking) = (unions, true);
        try
        {
            if (Expand(macro, form, env) is not List code) return;
            var cases = new System.Collections.Generic.List<string>();
            string? union = null;
            foreach (var part in code.Rest.OfType<List>())
                switch (part is { IsEmpty: false, First: Symbol head } ? Unprefixed(head.Name) : null)
                {
                    case "defrecord":
                        cases.Add(ReadDefrecord(part, env).Name.Name);
                        CheckRecordMetadata(part);
                        break;
                    case "defunion-types": union = ReadDefunionTypes(part).Name.Name; break;
                    case "%union-made" when part[2] is StringValue name: union = name.Value; break;
                }

            // One inside a function makes nothing until the function is called.
            if (union is null || unions is not { AtTop: true }) return;
            // A union replaces an earlier one of its name, so that one's cases are free again.
            foreach (var old in unions.Cases.Where(c => c.Value == union).Select(c => c.Key).ToList())
                unions.Cases.Remove(old);
            foreach (var name in cases) unions.Cases[name] = union;
            unions.Generic.Remove(union);
            if (form.Count > 1 && form[1] is Symbol written && GenericName.Split(written.Name).Variables.Count > 0)
                unions.Generic.Add(union);
        }
        finally
        {
            (_notedUnions, _checking) = (outer, false);
        }
    }

    // (%noted-union case) is the union above that has the case, or nil, and (%noted-union? name) whether one is so named.
    private void DefineNotedUnions()
    {
        DefineBuiltin("%noted-union", args =>
            _notedUnions?.Cases.GetValueOrDefault(((StringValue)args[0]).Value) is { } union
                ? new StringValue(union)
                : NilValue.Instance);
        DefineBuiltin("%noted-union?", args =>
            Boolean(_notedUnions?.Cases.ContainsValue(((StringValue)args[0]).Value) == true));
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
