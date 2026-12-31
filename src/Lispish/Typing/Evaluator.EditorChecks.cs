namespace Lispish;

// Which constraints of a program an editor runs: those whose :check is proven pure. A text is never run to find out.
public sealed partial class Evaluator
{
    // What a text defines, as far as a check of it may use it.
    internal sealed record TextScope(Environment Env, IReadOnlySet<string> Atoms, DotNetDeclarations Declarations);

    // The declarations of .NET members are those of the session and then of the modules that the text requires and of
    // the text, over those of the packages.
    internal TextScope ScopeOfText(
        IReadOnlyList<SExprBase> forms, IEnumerable<IReadOnlyList<SExprBase>>? modules = null,
        IEnumerable<PackageLibrary>? libraries = null, IReadOnlySet<string>? trusted = null)
    {
        var scope = new Environment(_core);
        var atoms = new HashSet<string>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var form in forms.OfType<List>())
        {
            if (form is not { Count: >= 2, First: Symbol head }) continue;
            var word = Unprefixed(head.Name);
            var defined = form[1] as Symbol ?? (form[1] is List { IsEmpty: false } signature ? signature.First as Symbol : null);
            if (defined is null || !word.StartsWith("def", StringComparison.Ordinal)) continue;
            var name = defined.Name;
            if (word is "def" && form.Count == 3 && form[2] is List { IsEmpty: false, First: Symbol { Name: "atom" } })
                atoms.Add(name);
            var function = taken.Add(name) && word is "defn" ? FunctionIn(name, form, scope) : null;
            // A name that the text gives some other meaning is no longer the language's, and what it is cannot be told.
            scope.Define(name, function ?? (SExprBase)NilValue.Instance);
        }

        var program = new DeclarationSet(_declaredMembers);
        foreach (var file in (modules ?? []).Append(forms))
            program.Add(DotNetDeclarations.Read(file, written => NamedDotNetType(written, scope)));
        return new TextScope(scope, atoms, Declarations(program, libraries, trusted));
    }

    // (defn name doc? [parameter...] body...), made without running any of it; null for any other writing.
    private ClosureValue? FunctionIn(string name, List form, Environment scope)
    {
        var at = DefnLayout.ParametersAt(form);
        if (form.Count <= at + 1 || BindingList.Items(form[at]) is not { } parameters) return null;
        var body = form.Rest.Rest;
        for (var i = 2; i < at + 1; i++) body = body.Rest;
        return MadeWithoutRunning(name, BindingList.Build([.. parameters], form.Position), body, scope);
    }

    private ClosureValue? MadeWithoutRunning(string? name, List parameters, List body, Environment scope)
    {
        try
        {
            return MakeClosure(name, parameters, body, scope, default, running: false,
                named: written => TypeWithoutRunning(written) ?? TypeExpr.Any);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    // The function that :check or :error is, where it is one that is pure: written out, or named.
    private SExprBase? Pure(SExprBase written, TextScope? text)
    {
        var value = written;
        if (text is not null)
        {
            value = written switch
            {
                Symbol { Package: null } symbol when text.Env.TryLookup(symbol.Name, out var found) => found,
                List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda
                    when BindingList.Items(lambda[1]) is { } parameters =>
                    MadeWithoutRunning(null, BindingList.Build([.. parameters], lambda.Position), lambda.Rest.Rest, text.Env)!,
                _ => NilValue.Instance
            };
        }

        if (value is not (ClosureValue or BuiltinFunction or GenericFunction)) return null;
        var name = written is Symbol named ? named.Name : "fn";
        var env = text?.Env ?? _replScope ?? _global;
        return EffectsOf(value, name, env, text?.Declarations, running: true).IsPure ? value : null;
    }

    // The constraint with what an editor may run of it: its own :check and :error, each only where it is proven pure.
    // Without a text, they are values of the session.
    internal Constraint Judging(Constraint constraint, TextScope? text)
    {
        if (constraint.IsBuiltIn || constraint.Source is not { } source) return constraint;
        // A text stays as it is, so what is pure in it is worked out once. A session's functions may be defined again.
        var proven = new Dictionary<SExprBase, SExprBase?>(ReferenceEqualityComparer.Instance);
        SExprBase? Ran(SExprBase written, SExprBase value, IReadOnlyList<SExprBase> arguments)
        {
            SExprBase? function;
            if (text is null) function = Pure(written, text);
            else if (!proven.TryGetValue(written, out function)) proven[written] = function = Pure(written, text);
            if (function is null) return null;
            try
            {
                return WithinEditorLimits(() => Invoke(function, [value, .. arguments], default));
            }
            catch (Exception e) when (e is EvalException or StepLimitExceeded or InvalidCastException or ArgumentException
                or OverflowException or OutOfMemoryException)
            {
                // One that cannot answer is left to running.
                return null;
            }
        }

        return constraint with
        {
            Proven = (value, args) => Ran(source.Check, value, args) is not BooleanValue { Value: false },
            ProvenSays = source.Error is not { } error
                ? null
                : (value, args) => (Ran(error, value, args) as StringValue)?.Value
        };
    }

    // The errors of the definitions of a text that declare themselves pure and are not.
    internal IEnumerable<EvalException> BrokenPurity(IReadOnlyList<SExprBase> forms, TextScope text)
    {
        foreach (var form in forms.OfType<List>())
        {
            if (form is not { Count: >= 2, First: Symbol head } || Unprefixed(head.Name) != "defn"
                || form[1] is not Symbol { Name: var name } || !text.Env.TryLookup(name, out var value)
                || value is not ClosureValue { DeclaredPure: true } closure)
                continue;
            var walk = new EffectWalk(this, text.Declarations) { Atoms = text.Atoms };
            walk.Asked(closure, name);
            // A name that the text does not have may be another file's.
            var found = new Effects([.. walk.Found.Causes.Where(c => c.Effect != Effect.Unknown)], []);
            if (NotPure(closure, found) is { } broken) yield return broken;
        }
    }

    // What a dosync of a text does that a retry would do again.
    internal IEnumerable<(Diagnostic Diagnostic, SourcePosition At, string Message)> RepeatedEffects(
        IReadOnlyList<SExprBase> forms, TextScope text)
    {
        var found = new System.Collections.Generic.List<(Diagnostic, SourcePosition, string)>();
        foreach (var form in forms) Visit(form, new());
        return found;

        void Visit(SExprBase code, Locals locals)
        {
            if (code is VectorValue vector)
                foreach (var item in vector.Items) Visit(item, locals);
            if (code is not List { IsEmpty: false } list) return;
            if (list.First is Symbol { Package: null, Name: "dosync" or "dosync-async" })
            {
                var walk = new EffectWalk(this, text.Declarations) { Atoms = text.Atoms };
                foreach (var item in list.Rest) walk.Code(item, text.Env, new(locals), "dosync");
                foreach (var cause in walk.Found.Causes.Where(c => c.Repeats))
                {
                    var called = cause.Called;
                    var message = $"dosync: {called} has an effect that is repeated if the transaction is retried";
                    var at = cause.At.IsKnown ? cause.At : list.Position;
                    found.Add((new Diagnostic("Effect in a transaction")
                    {
                        IsWarning = true,
                        Primary = new Label(default, "a retry does this again"),
                        Text = message,
                        Hint = "Wrap it in after-commit, or move it out of the dosync."
                    }, at, message));
                }

                return;
            }

            // Whatever a form around it names may be what is called within.
            var inner = locals;
            if (list.First is Symbol { Name: var head }
                && (head.StartsWith("def", StringComparison.Ordinal) || DefinitionHeads.IsLambda(head) || head is "let" or "loop" or "for" or "doseq"))
            {
                inner = new(locals);
                foreach (var part in list.Rest.Take(head.StartsWith("def", StringComparison.Ordinal) ? 3 : 1))
                    if (part is VectorValue or List) EffectWalk.Bind(part, inner);
            }

            foreach (var item in list) Visit(item, inner);
        }
    }
}
