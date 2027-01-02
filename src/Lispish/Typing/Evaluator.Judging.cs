using System.Text.RegularExpressions;

namespace Lispish;

// What is said before running of the values that declared types refuse. Each error is made by what makes it at run time,
// so that both say the same.
public sealed partial class Evaluator
{
    /// <summary>
    /// What a name means as a type without running anything, where it is built in, imported by the language or .NET's;
    /// null where only the program can tell, or nothing has the name.
    /// </summary>
    internal TypeExpr? TypeWithoutRunning(Symbol written, Environment? env = null)
    {
        try
        {
            return TypeNamedBy(written, env ?? _global);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    /// <summary>What a name is bound to in a scope, or in the core library without one; nothing is run.</summary>
    internal SExprBase? ValueWithoutRunning(string name, Environment? env = null) =>
        (env ?? _core).TryLookup(name, out var value) ? value : null;

    /// <summary>Whether a name is an alias of a .NET type in a scope, or in the core library without one.</summary>
    internal bool IsAliasWithoutRunning(string name, Environment? env = null) =>
        (env ?? _core).TryLookupAlias(name, out _);

    internal static Diagnostic UnknownTypeDiagnostic(Symbol written) => UnknownType(written).Diagnostic;

    /// <summary>
    /// The types declared for the parameters of a function that is read and not run; null if it declares none, or cannot
    /// be read.
    /// </summary>
    internal ClosureValue? ReadWithoutRunning(string name, List parameters, Func<Symbol, TypeExpr> named,
        SExprBase? declaration = null, SExprBase? returns = null, IReadOnlyList<string>? typeVariables = null,
        Func<string, Constraint?>? constraints = null)
    {
        try
        {
            if (returns is null && declaration is null && SplitTypes(parameters).Types is null) return null;
            var written = new System.Collections.Generic.List<SExprBase>();
            if (returns is not null) written.AddRange([new KeywordValue("returns"), returns]);
            if (declaration is not null) written.Add(declaration);
            written.Add(NilValue.Instance);
            var body = BindingList.Build([.. written], default);
            return MakeClosure(name, parameters, body, _global, default, running: false, named, typeVariables, constraints);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    /// <summary>The error of a function whose last form is a literal that its :returns refuses, or null.</summary>
    internal EvalException? UnfitResult(ClosureValue closure, SExprBase last, Conversions? declaredHere = null)
    {
        var conversions = declaredHere ?? _conversions;
        return closure.Returns is { } returns
            ? Judged(closure.Name ?? "the function", TheResult, returns, last, last.Position,
                () =>
                {
                    var tried = TriedReading(last, returns.Type, conversions);
                    return Unconverted(closure.Name ?? "the function", TheResult, returns, last, tried, last, last.Position)
                        ?? WrongResult(closure.Name ?? "the function", returns, AsChecked(last, tried), last.Position);
                }, converts: true, conversions)
            : null;
    }

    /// <summary>The error of an async function whose result is a call that is not awaited.</summary>
    internal static EvalException TaskResult(string function, DeclaredParameter returns, List call, Symbol called)
    {
        var shown = Blame.ShownWithin(call, 60);
        var message = $"{function}: the result must be {returns.Type}, but {shown} is a task";
        return new EvalException(message, call.Position)
        {
            Explain = _ => new Diagnostic("Wrong result")
            {
                Primary = new Label(default, "this call gives a task"),
                Secondary = returns.At.IsKnown ? [new Label(returns.At, "the result is declared here")] : [],
                Text = $"{called.Name} is async, so calling it gives a task. "
                       + $"{function} returns that task, not what the task gives.",
                Hint = $"Use await, as (await {shown})."
            }
        };
    }

    /// <summary>
    /// The error of a function given for a parameter that takes another number of arguments than it is called with, or
    /// null.
    /// </summary>
    internal static EvalException? UnfitArity(string function, DeclaredParameter declared, FunctionType asked,
        SExprBase given, IEnumerable<SExprBase> parameters)
    {
        var named = given is Symbol symbol ? symbol.Name : "this function";
        var (required, most) = CallSignature.Of(named, parameters.Select(p => p.ToSyntax())).Arity;
        var called = asked.Parameters.Count;
        if (called >= required && called <= most) return null;
        static string Count(int n) => n == 1 ? "1 argument" : $"{n} arguments";
        var takes = most == int.MaxValue ? $"at least {Count(required)}"
            : most > required ? $"{required} to {most} arguments"
            : Count(required);
        var message = $"{function}: {declared.Name} must be {declared.Written}, but {named} takes {takes}, not {called}";
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic("Wrong number of parameters")
            {
                Headline = $"`{named}` takes {takes}, not {called}",
                Primary = new Label(default, $"{named} takes {takes}"),
                Secondary = declared.At.IsKnown
                    ? [new Label(declared.At, $"{declared.Name} is called with {Count(called)}")]
                    : [],
                Text = message,
                Hint = $"Give a function that takes {Count(called)}, or change the type of {declared.Name}."
            }
        };
    }

    /// <summary>The error of a body that ends in what is not of the type variable that its function returns.</summary>
    internal static EvalException NotOfVariable(string function, DeclaredParameter returns, SExprBase last, TypeExpr? given)
    {
        var kind = given is null ? Blame.Describe(last) : Inference.Article(given.ToString());
        var message = $"{function}: the result must be {returns.Type}, but {Blame.ShownWithin(last, 60)} is {kind}";
        return new EvalException(message, last.Position)
        {
            Explain = _ => new Diagnostic("Wrong result")
            {
                Primary = new Label(default, $"this is {kind}, not {returns.Type}"),
                Secondary = returns.At.IsKnown ? [new Label(returns.At, "the result is declared here")] : [],
                Text = $"{returns.Type} stands for whatever type the caller uses, so only a value that came in as "
                       + $"{returns.Type} can be returned.",
                Hint = given is null
                    ? $"Return a value of type {returns.Type}, or change :returns."
                    : $"Return a value of type {returns.Type}, or declare :returns {given}."
            }
        };
    }

    /// <summary>The errors of the literal defaults of a definition that do not fit their types.</summary>
    internal IEnumerable<EvalException> UnfitDefaults(ClosureValue closure)
    {
        if (closure.Types is not { } types) yield break;
        for (var i = 0; i < types.Each.Length; i++)
            if (types.Each[i] is { } declared && closure.Defaults[i] is { } fallback && IsRefused(fallback, declared))
                yield return WrongDefault(closure.Name ?? "the function", declared, fallback, fallback.Position);
    }

    /// <summary>
    /// The errors of the arguments of a call that its declared types refuse: literals, and names that
    /// <paramref name="declaredAs"/> knows the type of.
    /// </summary>
    internal IEnumerable<EvalException> UnfitArguments(ClosureValue closure, List call,
        Func<SExprBase, DeclaredParameter?> declaredAs, Func<Symbol, bool> isLanguage, Judgements judgements)
    {
        if (closure.Types is not { } types) yield break;
        var name = CalledName(closure, call);
        foreach (var (index, argument) in Placed(closure, call))
            if (types.Each[index] is { } declared
                && Unfit(name, declared, argument, call, declaredAs, isLanguage, judgements, converts: true) is { } wrong)
                yield return wrong;
    }

    // Which parameter each argument of a call is for, as far as that can be told.
    internal static IEnumerable<(int Parameter, SExprBase Argument)> Placed(ClosureValue closure, List call)
    {
        var arguments = call.Rest.ToArray();
        var positional = closure.Required + closure.OptionalCount;
        for (var i = 0; i < arguments.Length; i++)
        {
            int index;
            if (i < positional) index = i;
            else if (closure.IsVariadic) index = positional;
            else if (closure.KeyCount > 0 && i + 1 < arguments.Length && arguments[i] is KeywordValue keyword)
            {
                index = closure.Parameters.IndexOf(keyword.Name, closure.FirstKeyIndex);
                i++;
            }
            else break;

            if (index >= 0) yield return (index, arguments[i]);
        }
    }

    // A rule looks at a value as it arrives, converted if the parameter's type calls for it.
    private static SExprBase? Arrived(CallSignature signature, string name, SExprBase? value) =>
        value is not null && signature.Parameters.FirstOrDefault(p => p.Name.TrimEnd() == name)?.Type is { } type
        && !Admit.Accepts(value, type) && Arrival(value, type, new Conversions()) is { } arrived
            ? arrived
            : value;

    /// <summary>The error of a rule that a call, as it is written, breaks, or null.</summary>
    internal static EvalException? BrokenRule(CallSignature signature, List call)
    {
        var arguments = call.Rest.ToArray();
        if (!signature.Accepts(arguments.Length)) return null;
        var written = RuleCheck.Written(signature, arguments, a => (a as KeywordValue)?.Name, out var fits);
        if (!fits) return null;

        bool Given(string name) => written.ContainsKey(name);
        SExprBase? ValueOf(string name) => Arrived(signature, name, RuleCheck.ValueOf(signature, written, name, complete: true));
        bool IsKey(string name) => signature.Parameters.Any(p => p.Kind == ParameterKind.Key && p.Name == name);
        if (RuleCheck.Of(signature.Rules, Given, ValueOf, complete: true).FirstOrDefault() is not { } broken) return null;
        var (keyword, value) = written.GetValueOrDefault(broken.Name);
        var at = (broken.Rule.Kind == RuleKind.Limit ? value : keyword ?? value)?.Position ?? default;
        var called = call.First is Symbol head ? head.Name : signature.Name;
        return RuleCheck.Error(called, broken, IsKey, Given, ValueOf, at, call.Position);
    }

    /// <summary>The error of (def (name :type T) literal) where the literal is not of the type, or null.</summary>
    internal EvalException? UnfitDefinition(Symbol name, SExprBase type, SExprBase value,
        Func<Symbol, TypeExpr> named,
        Func<string, Constraint?>? constraints = null, Conversions? declaredHere = null)
    {
        try
        {
            var declared = ReadDeclared(name.Name, type, name, _global, running: false, named, constraints: constraints);
            return Judged("def", declared.Name, declared, value, value.Position,
                () => WrongDefinition(name, declared, value, value), converts: false, declaredHere ?? _conversions);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    // What is said of a literal, or of a map or vector that is written out, that the type refuses.
    private static EvalException? Judged(string name, string subject, DeclaredParameter declared, SExprBase code,
        SourcePosition at, Func<EvalException> whole, bool converts, Conversions conversions)
    {
        if (!TypeSyntax.IsLiteral(code) && code is not (MapValue or VectorValue or SetValue)) return null;
        Mismatch? found;
        using var reading = EditorLimits.Reading();
        try
        {
            found = Admit.FirstRefusal(code, declared.Type, written: true, passes: null);
        }
        catch (Exception e) when (e is EvalException or InvalidCastException or ArgumentException or RegexMatchTimeoutException)
        {
            // A bound that is not written out, or a pattern that is not one, is left to running.
            return null;
        }

        // A converter is not run, so a value that :accepts lists is taken to arrive well.
        if (converts && TypeSyntax.IsLiteral(code) && declared.Admission?.Accepting(code) is not null) return null;
        var arrives = converts && Arrival(code, declared.Type, conversions) is not null;
        if (arrives && declared.Admission is { Converted: false }) return whole();
        if (converts && declared.Admission?.IsRejected(code) == true && (arrives || found is null)) return whole();
        if (converts && found is null && declared.Admission is { } admission
            && !admission.Allows(Converted(code, declared.Type) != code || NamesAMember(code, declared.Type)
                ? Way.Converted : Admission.WayOf(code, declared.Type)))
            return whole();
        if (found is null || arrives) return null;
        if (found is { Trouble: Trouble.Wrong, Path.Count: 0 }) return whole();
        var position = found.PositionIn(code, out var reached);
        return Inside(name, subject, declared, found, position.IsKnown ? position : at, reached && position.IsKnown);
    }

    // A keyword that names an enum's member becomes it, which is read here from the defenum's values.
    private static bool NamesAMember(SExprBase code, TypeExpr wanted) =>
        code is KeywordValue && ImplicitConversion.Choices(wanted).Any(c => c is ValuesType { IsEnum: true } values && values.Has(code));

    // What converting a literal comes to, as running would find.
    private static ImplicitConversion.Outcome? TriedReading(SExprBase code, TypeExpr wanted, Conversions conversions)
    {
        if (!TypeSyntax.IsLiteral(code)) return null;
        using var reading = EditorLimits.Reading();
        return ImplicitConversion.Of(code, wanted, conversions);
    }

    // The type that a literal arrives as, where it is converted and the parameter lets it; null otherwise.
    internal static string? ConvertedTo(SExprBase code, TypeExpr type, Admission admission, Conversions conversions)
    {
        // What a filter function decides is only known as the program runs.
        var accepting = admission.Accepting(code) is not null;
        if (!accepting && (admission.Written is not null || admission.IsRejected(code))) return null;
        if (accepting)
            return Admit.Accepts(code, type) ? null : type.ToString();
        if (!admission.Converted || Admit.Accepts(code, type)) return null;
        // A conversion of the program's own is not run, so its type is what is shown.
        return TriedReading(code, type, conversions) switch
        {
            ImplicitConversion.Own own => own.Conversion.To,
            _ => Arrival(code, type, conversions) is { } arrived ? TypeOf(arrived).ToSyntax() : null
        };
    }

    // What a literal is converted to, where the type takes the result; null where it does not.
    private static SExprBase? Arrival(SExprBase code, TypeExpr wanted, Conversions conversions)
    {
        try
        {
            return TriedReading(code, wanted, conversions) switch
            {
                ImplicitConversion.Made made when Admit.Accepts(made.Value, wanted) => made.Value,
                // A conversion is not run, so the value is taken to arrive well.
                ImplicitConversion.Own when !Admit.Accepts(code, wanted) => code,
                _ => null
            };
        }
        catch (Exception e) when (e is EvalException or InvalidCastException or ArgumentException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    // A test that was written is not run, so it is taken to pass.
    private static bool IsRefused(SExprBase value, DeclaredParameter declared)
    {
        if (!TypeSyntax.IsLiteral(value)) return false;
        using var reading = EditorLimits.Reading();
        try
        {
            return !Admit.Accepts(value, declared.Type);
        }
        catch (Exception e) when (e is EvalException or InvalidCastException or ArgumentException or RegexMatchTimeoutException)
        {
            // A bound that is not written out, or a pattern that is not one, is left to running.
            return false;
        }
    }

    /// <summary>The signature of a function of the core library that declares what it takes or returns, or null.</summary>
    internal CallSignature? LibrarySignature(string name) =>
        ValueWithoutRunning(name) is BuiltinFunction or ClosureValue or GenericFunction
        && SignaturesOf(name) is [var signature]
        && (signature.Parameters.Any(p => p.Type is not null) || signature is { Result: not null, IsAwaited: false })
            ? signature
            : null;

    /// <summary>As <see cref="UnfitArguments(ClosureValue, List, Func{SExprBase, DeclaredParameter}, Func{Symbol, bool})"/>, of a library function.</summary>
    internal IEnumerable<EvalException> UnfitArguments(CallSignature signature, List call,
        Func<SExprBase, DeclaredParameter?> declaredAs, Func<Symbol, bool> isLanguage, Judgements judgements, bool builtIn)
    {
        if (signature.Name is "reset!" or "compare-and-set!" && call.Count > 2 && signature.Accepts(call.Count - 1)
            && declaredAs(call[1]) is { } cell
            && Inference.HeldBy(cell.Type) is { } held && !Unify.HasVariables(held)
            && Unfit(signature.Name, new DeclaredParameter("value", held, held.ToString(), cell.At), call.Last(), call,
                declaredAs, isLanguage, judgements) is { } written0)
            yield return written0;

        if (signature.Name is "put!" && call.Count == 4 && declaredAs(call[1]) is { } dictionary
            && DictionaryTypes.Of(dictionary.Type) is var (key, value))
            foreach (var (name, wanted, argument) in new[] { ("key", key, call[2]), ("value", value, call[3]) })
                if (!wanted.Equals(TypeExpr.Any) && !Unify.HasVariables(wanted)
                    && !DictionaryTypes.Widens(dictionary.Type, wanted, argument, declaredAs(argument)?.Type)
                    && Unfit(signature.Name, new DeclaredParameter(name, wanted, wanted.ToString(), dictionary.At), argument,
                        call, declaredAs, isLanguage, judgements) is { } refused)
                    yield return refused;

        if (signature.Name is "get" && builtIn && call.Count is 3 or 4 && declaredAs(call[1]) is { } target)
        {
            if (GetByPosition(call, target.Type) is { } unkeyed) yield return unkeyed;
            else if (DictionaryTypes.Of(target.Type) is { Key: var sought } && !sought.Equals(TypeExpr.Any)
                     && !Unify.HasVariables(sought))
            {
                // get gives the default for a nil key.
                var taken = TypeSubstitution.Union(sought, TypeExpr.Nil);
                if (Unfit(signature.Name, new DeclaredParameter("key", taken, taken.ToString(), target.At), call[2],
                        call, declaredAs, isLanguage, judgements) is { } unsought)
                    yield return unsought;
            }
        }

        foreach (var (name, written, argument) in Placed(signature, call))
        {
            var declared = new DeclaredParameter(name, written, written.ToString(), default) { BuiltIn = builtIn };
            if (Unfit(signature.Name, declared, argument, call, declaredAs, isLanguage, judgements, converts: true) is { } wrong)
                yield return wrong;
        }
    }

    // The parameter of a library function that each argument of a call is for, where it says a type.
    internal static IEnumerable<(string Name, TypeExpr Type, SExprBase Argument)> Placed(CallSignature signature, List call)
    {
        var arguments = call.Rest.ToArray();
        // A call with the wrong number of arguments is reported as that, and which was meant for which is not known.
        if (!signature.Accepts(arguments.Length)) yield break;
        var parameters = signature.Parameters;
        var rest = parameters.FirstOrDefault(p => p.Kind == ParameterKind.Rest);
        // One written as taking two arguments, as "[n [:drop | :slide]]" is, leaves the places after it uncertain.
        var placed = parameters.TakeWhile(p => p.Kind is ParameterKind.Positional or ParameterKind.Optional && p.Arguments == 1).ToList();
        for (var i = 0; i < arguments.Length; i++)
        {
            Parameter? parameter;
            if (i < placed.Count) parameter = placed[i];
            else if (rest is not null) parameter = rest;
            else if (i + 1 < arguments.Length && arguments[i] is KeywordValue keyword)
            {
                parameter = parameters.FirstOrDefault(p => p.Kind == ParameterKind.Key && p.Name == keyword.Name);
                i++;
            }
            else break;

            if (parameter?.Type is { } written) yield return (parameter.Name, WithoutVariables(written), arguments[i]);
        }
    }

    // A library's type as an error says it, which names no variable: what has one in it is just the kind of thing it is.
    private static TypeExpr WithoutVariables(TypeExpr type) => type switch
    {
        _ when !Unify.HasVariables(type) => type,
        TypeVariable => TypeExpr.Any,
        NamedType n => new NamedType(n.Name),
        FunctionType => new NamedType("Function"),
        UnionType u => TypeSubstitution.Union([.. u.Choices.Select(WithoutVariables)]),
        _ => TypeExpr.Any
    };

    /// <param name="converts">Whether what is given there is converted as it arrives, as an argument of a function is.</param>
    internal EvalException? Unfit(string function, DeclaredParameter declared, SExprBase given, List call,
        Func<SExprBase, DeclaredParameter?> declaredAs, Func<Symbol, bool> isLanguage, Judgements judgements,
        bool converts = false)
    {
        converts &= !declared.BuiltIn;
        return Judged(function, declared.Name, declared, given, call.Position,
            () =>
            {
                var tried = !converts || declared.Admission?.Accepting(given) is not null && TypeSyntax.IsLiteral(given) ? null
                    : declared.Admission is { } admission && TypeSyntax.IsLiteral(given)
                      && Refusal(admission with { Function = null }, declared.Name, given, declared.Type,
                          Admit.Accepts(given, declared.Type), default) is { } refused ? refused
                    : TriedReading(given, declared.Type, judgements.Conversions);
                return Unconverted(function, declared.Name, declared, given, tried, given, call.Position)
                    ?? WrongType(function, declared, AsChecked(given, tried), given.Position, call.Position);
            }, converts, judgements.Conversions) is { } wrong ? wrong
        : converts && declared.Admission is { Accepts.Count: > 0 } admitted && declaredAs(given) is { } listed
          && admitted.Accepts.Any(a => Relations.Fits(listed.Type, a.Type)) ? null
        : JudgedItems(function, declared, given, declaredAs, isLanguage, judgements) is { } item ? item
        : declaredAs(given) is { } from && RaisedBy(given, from, declared.Type, judgements,
            converts && declared.Admission is not { Converted: false }) is { } raised
            ? Said(raised, function, declared, given, from)
            : converts && declared.Admission is { Derived: false } && declaredAs(given) is { } held && Derives(held.Type, declared.Type)
                ? RefusedDerived(function, declared, given, held.Type)
                : converts && declared.Admission is { Rejected: var rejected } && declaredAs(given) is { } typed
                  && typed.Type is NamedType { Name: "Integer" or "String" or "Double" or "Decimal" } known && rejected.Contains(known)
                    ? RefusedType(function, declared, given, known)
                    : null;
    }

    internal static EvalException WrongClass(string function, DeclaredParameter declared, string name, SExprBase made)
    {
        return WrongInferred(function, declared with { Type = new NamedType(declared.Written) }, made,
            new DeclaredParameter("it", new NamedType(name), name, default));
    }

    private static EvalException RefusedDerived(string function, DeclaredParameter declared, SExprBase code, TypeExpr held)
    {
        var what = $"{code.ToSyntax()} is {Inference.Article(held.ToString())}, and {declared.Name} takes no derived type";
        return RefusedCode(declared, code, what,
            $"{function}: {declared.Name} must be exactly {Inference.Article(declared.Written)}, but {what}",
            $"Give a value that is exactly {Inference.Article(declared.Written)}, or let :derived in.");
    }

    private static EvalException RefusedType(string function, DeclaredParameter declared, SExprBase code, TypeExpr held)
    {
        var what = $"{code.ToSyntax()} is {Inference.Article(held.ToString())}, which {declared.Name} does not take";
        return RefusedCode(declared, code, what, $"{function}: {declared.Name} refuses {held}, but {what}",
            $"Give a value of another type, or change what {declared.Name} lets in.");
    }

    // The error of code that is not written out, whose type the parameter does not let in.
    private static EvalException RefusedCode(DeclaredParameter declared, SExprBase code, string what, string message, string hint) =>
        new(message, code.Position)
        {
            Explain = _ => new Diagnostic("Type refused")
            {
                Primary = new Label(default, what),
                Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{declared.Name} is declared here")] : [],
                Text = message,
                Hint = hint
            }
        };

    // Whether every value of the one type is of a type derived from the other.
    private static bool Derives(TypeExpr given, TypeExpr wanted) =>
        given is NamedType { Arguments.Count: 0 } from && wanted is NamedType { Arguments.Count: 0 } to
        && TypeRules.Find(from.Name) is { } source && TypeRules.Find(to.Name) is { IsClass: true } target
        && source != target && target.IsAssignableFrom(source);

    private static Question? RaisedBy(SExprBase given, DeclaredParameter from, TypeExpr wanted, Judgements judgements,
        bool converts) =>
        given switch
        {
            // What a written collection holds has been judged item by item, so only its kind is left.
            VectorValue or SetValue or MapValue => judgements.Raised(given, Head(from.Type), Head(wanted), from.Lookup),
            Symbol or List => judgements.Raised(given,
                    from.Exact ? ClassConstraints.Made(from.Type)
                        : converts ? ImplicitConversion.Arriving(from.Type, wanted, judgements.Conversions) : from.Type, wanted, from.Lookup, IsDeclared(from),
                    from.Branched)
                ?? (from.Type.Spelling.Because is not null && Relations.Refuses(Head(from.Type), Head(wanted)) ? Question.NeverFits : null),
            _ => null
        };

    // A call with no Why is typed by what the function is declared to return.
    internal static bool IsDeclared(DeclaredParameter known) =>
        known.CopyOf is not null || known.OwnChoices || known is { Why: null, FoundBy: null };

    private static EvalException Said(Question raised, string function, DeclaredParameter declared, SExprBase given,
        DeclaredParameter from) =>
        raised is Question.MayBeNil or Question.NilFromLookup
            ? MayBeNil(raised, function, declared, given, from)
            : raised == Question.BroaderType
                ? Broader(function, declared, given, from.CopyOf ?? from)
            : raised == Question.OtherChoice
                ? OtherChoice(function, declared, given, from.CopyOf ?? from)
                : raised == Question.UnknownServer
                    ? UnknownServer(function, declared, given)
                    : WrongKnown(function, declared, given, from);

    private static EvalException UnknownServer(string function, DeclaredParameter declared, SExprBase given)
    {
        var shown = Blame.ShownWithin(given, 60);
        var subject = declared.Name == TheResult ? "the result" : declared.Name;
        var message = $"{function}: {subject} must be {declared.Written}, and which server {shown} runs is unknown until it runs";
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic("Unknown server")
            {
                Headline = $"Which server `{shown}` runs is unknown",
                Primary = new Label(default, $"which server {shown} runs is unknown until it runs"),
                Text = message,
                Hint = $"Check it with (expect {declared.Written} {shown}), or declare it as {declared.Written} where it comes from."
            }
        };
    }

    private static EvalException OtherChoice(string function, DeclaredParameter declared, SExprBase given,
        DeclaredParameter from)
    {
        var expected = Description(declared.Type) ?? declared.Written;
        var shown = Blame.ShownWithin(given, 60);
        var result = declared.Name == TheResult;
        var subject = result ? "the result" : declared.Name;
        var message = $"{function}: {subject} must be {expected}, but {shown} may be another type";
        var hint = "Test which it is first, with match or matches?"
            + (!declared.At.IsKnown ? "."
                : result ? $", or declare :returns {from.Type}."
                : $", or declare {subject} as {from.Type}.");
        return new EvalException(message, given.Position)
        {
            Widen = declared.At.IsKnown
                ? (declared.At, result ? ":returns" : declared.Name, declared.Type.ToString()!, TypeSubstitution.Union(declared.Type, from.Type).ToString()!)
                : null,
            Explain = _ => new Diagnostic(TitleOf(Question.OtherChoice))
            {
                Headline = $"`{shown}` may be another type",
                Primary = new Label(default, $"this may be another type, as it is {from.Type}"),
                Secondary = from.At.IsKnown ? [new Label(from.At, from.Why ?? $"{from.Name} is declared {from.Written}")] : [],
                Text = message,
                Hint = hint
            }
        };
    }

    private static EvalException Broader(string function, DeclaredParameter declared, SExprBase given,
        DeclaredParameter from)
    {
        var expected = Description(declared.Type) ?? declared.Written;
        var shown = Blame.ShownWithin(given, 60);
        var subject = declared.Name == TheResult ? "the result" : declared.Name;
        var message = $"{function}: {subject} must be {expected}, but {shown} may be another type"
                      + Differs(from.Type, declared.Type);
        var converting = ConvertingNumber(declared.Type, from.Type, given.Position);
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic(TitleOf(Question.BroaderType))
            {
                Primary = new Label(default, $"this may be another type, as it is {from.Type}"),
                Secondary = from.At.IsKnown ? [new Label(from.At, from.Why ?? $"{from.Name} is declared {from.Written}")] : [],
                Text = message,
                Hint = converting?.Hint
                       ?? $"Check it first, with matches? or expect, or declare it as {declared.Type} where it comes from.",
                Fixes = converting?.Fixes ?? []
            }
        };
    }

    internal static string TitleOf(Question raised) => raised switch
    {
        Question.MayBeNil => "May be nil",
        Question.NilFromLookup => "Lookup may give nil",
        Question.OtherChoice or Question.BroaderType => "May be another type",
        _ => "Wrong type"
    };

    private static EvalException MayBeNil(Question raised, string function, DeclaredParameter declared, SExprBase given,
        DeclaredParameter from)
    {
        var expected = Description(declared.Type) ?? declared.Written;
        var shown = Blame.ShownWithin(given, 60);
        // Where nil is not a choice of the type itself, it is among what the type holds.
        var itself = from.Type is UnionType union && union.Choices.Contains(TypeExpr.Nil);
        var nil = itself ? "may be nil" : "may hold nil";
        var result = declared.Name == TheResult;
        var subject = result ? "the result" : declared.Name;
        var message = $"{function}: {subject} must be {expected}, but {shown} {nil}";
        var wider = TypeSubstitution.Union(declared.Type, TypeExpr.Nil);
        // A built-in's parameter, or an item of what is written out, is not the reader's to declare.
        var theirs = declared.At.IsKnown;
        var hint = !itself ? $"Give a value for each nil with ?? where {shown} is made"
                + (theirs ? $", or declare {subject} to take nil." : ".")
            : result && theirs ? $"Give a value for nil, as in (?? {shown} fallback), or declare :returns {wider}."
            : $"Give a value for nil, as in (?? {shown} fallback)"
              + (theirs ? $", test it with some? or if-let, or declare {subject} as {wider}." : ", or test it with some? or if-let.");
        var source = from.At.IsKnown ? from.Why ?? $"{from.Name} is declared {from.Written}" : null;
        return new EvalException(message, given.Position)
        {
            Widen = theirs && itself ? (declared.At, result ? ":returns" : declared.Name, declared.Type.ToString()!, wider.ToString()!) : null,
            Explain = _ => new Diagnostic(TitleOf(raised))
            {
                Headline = $"`{shown}` {nil}",
                Primary = new Label(default, $"this {nil}, as it is {from.Type}"),
                Secondary = source is null ? [] : [new Label(from.At, source)],
                Text = message,
                Hint = hint
            }
        };
    }

    internal static EvalException TypeChanged(Symbol name, TypeExpr began, TypeExpr given, SExprBase value)
    {
        var (was, now) = (Inference.Article(Unify.Show(began)), Inference.Article(Unify.Show(given)));
        var message = $"set!: {name.Name} starts as {was}, but is given {now}";
        return new EvalException(message, value.Position)
        {
            Explain = _ => new Diagnostic("Changed type")
            {
                Headline = $"`{name.Name}` starts as {was}, so it cannot be {now}",
                Primary = new Label(default, $"this is {now}"),
                Secondary = [new Label(name.Position, $"{name.Name} starts here as {was}")],
                Text = message,
                Hint = $"Give the new value another name, or start {name.Name} with a value of that type."
            }
        };
    }

    private static EvalException WrongKnown(string function, DeclaredParameter declared, SExprBase given, DeclaredParameter known)
    {
        // Two records of one name are told apart by their modules.
        var wanted = RecordsIn(declared.Type).ToList();
        if (RecordsIn(known.Type).Any(given => wanted.Any(w => w.Name == given.Name && w.Module != given.Module)))
        {
            var (full, its) = (InFull(declared.Type), InFull(known.Type));
            declared = declared with { Type = full, Written = full.ToString() };
            known = known with { Type = its, Written = its.ToString() };
        }

        var wants = TypeSubstitution.WithoutNil(declared.Type);
        if (IsLazy(TypeSubstitution.WithoutNil(known.Type))
            && (wants is BoundedType bounded ? bounded.Type : wants) is NamedType { Name: "List" } list)
            return LazyForList(function, declared, list, given, known);

        return known.Why is null ? WrongName(function, declared, given, known) : WrongInferred(function, declared, given, known);
    }

    private static bool IsLazy(TypeExpr type) => type switch
    {
        NamedType { Name: "LazySeq" } => true,
        UnionType union => union.Choices.All(IsLazy),
        _ => false
    };

    private static EvalException LazyForList(string function, DeclaredParameter declared, NamedType list,
        SExprBase given, DeclaredParameter known)
    {
        var expected = Description(declared.Type) ?? declared.Written;
        var message = $"{function}: {declared.Name} must be {expected}, but was given {Blame.ShownWithin(given, 60)}, which is a lazy sequence";
        var from = known.At.IsKnown ? known.Why ?? $"{known.Name} is declared {known.Written}" : null;
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic("Wrong type")
            {
                Primary = new Label(default, $"this is a lazy sequence, not {Inference.Article(expected)}"),
                Secondary = from is null ? [] : [new Label(known.At, from)],
                Text = message,
                Hint = $"Declare {declared.Name} as {SeqInPlaceOf(declared.Type, list)}, which takes any sequence."
            }
        };
    }

    private static IEnumerable<DeclaredType> RecordsIn(TypeExpr type) => type switch
    {
        DeclaredType { IsRecord: true } record => [record],
        NamedType named => named.Arguments.SelectMany(RecordsIn),
        UnionType union => union.Choices.SelectMany(RecordsIn),
        _ => []
    };

    private static TypeExpr InFull(TypeExpr type) => type switch
    {
        DeclaredType { IsRecord: true, Module.Length: > 0 } record => new NamedType($"{record.Module}/{record.Name}"),
        NamedType named => new NamedType(named.Name, [.. named.Arguments.Select(InFull)]),
        UnionType union => TypeSubstitution.Union([.. union.Choices.Select(InFull)]),
        _ => type
    };

    // An item of a collection that is written out, or made by one of the language's functions, that no value of its
    // type can be. Literals in [..] and {..} are Judged's to find, which leaves sets, calls and what is worked out.
    private EvalException? JudgedItems(string function, DeclaredParameter declared, SExprBase given,
        Func<SExprBase, DeclaredParameter?> declaredAs, Func<Symbol, bool> isLanguage, Judgements judgements)
    {
        DeclaredParameter Expected(TypeExpr type) => declared with { Type = type, Written = type.ToString() };

        var raised = new Dictionary<SExprBase, Question>(ReferenceEqualityComparer.Instance);
        bool Reports(SExprBase item, TypeExpr type)
        {
            if (TypeSyntax.IsLiteral(item)) return IsRefused(item, Expected(type));
            if (item is not (Symbol or List) || declaredAs(item) is not { } known
                || judgements.Raised(item, known.Type, type, known.Lookup, IsDeclared(known), known.Branched) is not { } question)
                return false;
            raised[item] = question;
            return true;
        }

        if (Admit.WrittenRefusals(given, declared.Type, isLanguage, Reports).FirstOrDefault() is not { } found)
            return null;

        var wrong = found.Value;
        if (TypeSyntax.IsLiteral(wrong))
            return Inside(function, declared.Name, declared, found,
                wrong.Position.IsKnown ? wrong.Position : given.Position, wrong.Position.IsKnown);
        var from = declaredAs(wrong)!;
        var named = Expected(found.Type) with { Name = Where(found, declared.Name), At = default };
        return Said(raised.GetValueOrDefault(wrong, Question.NeverFits), function, named, wrong, from);
    }

    // A container without what it holds, as one case of a match-arg that is a List is never a Map.
    private static TypeExpr Head(TypeExpr type) =>
        type is NamedType { Arguments.Count: > 0 } named ? new NamedType(named.Name) : type;

    // The key at which two shapes part, as a sentence to add to a message, or nothing where it is not at a key.
    private static string Differs(TypeExpr given, TypeExpr wanted)
    {
        var steps = new System.Collections.Generic.List<PathStep>();
        var why = Relations.Relate(given, wanted).Why;
        for (var next = why; next is not null; next = next.Because)
        {
            steps.AddRange(next.Path);
            why = next;
            // Which of several types was meant cannot be told.
            if (TypeSubstitution.WithoutNil(next.Wanted) is UnionType) return "";
        }

        // A step with neither is the place of a type argument, which is no item of the value.
        if (why is null || steps.Count == 0 || !steps.All(s => s.Key is not null || s.Field is not null)) return "";
        steps.Reverse();
        var where = string.Join(" of ", Nearest(steps.Select(s => s.ToString()).ToList()));
        return why.Kind == ReasonKind.MissingKey
            ? $". The value given may have no {where}"
            : $". The {where} is {why.Given} in the value given, but must be {why.Wanted}";
    }

    private static EvalException WrongInferred(string function, DeclaredParameter declared, SExprBase given, DeclaredParameter from)
    {
        var expected = Description(declared.Type) ?? Unify.Show(declared.Type);
        var message = $"{function}: {declared.Name} must be {expected}, but was given {Blame.ShownWithin(given, 60)}, which is {Inference.Article(from.Written)}"
            + Differs(from.Type, declared.Type);
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic("Wrong type")
            {
                Headline = Differs(from.Type, declared.Type).Length > 0
                    ? null : Headlines.MustBe(declared.Name, declared.Type, Description(declared.Type)),
                Primary = new Label(default, $"this is {Inference.Article(from.Written)}"),
                Secondary = from.At.IsKnown ? [new Label(from.At, from.Why!)] : [],
                Text = message,
                Hint = ConvertingNumber(declared.Type, from.Type, given.Position)?.Hint
                    ?? (declared.BuiltIn ? BuiltInAdvice(declared) : $"Give {declared.Name} a value that fits, or change the declared type."),
                Fixes = ConvertingNumber(declared.Type, from.Type, given.Position)?.Fixes ?? []
            }
        };
    }

    private static EvalException WrongName(string function, DeclaredParameter declared, SExprBase given, DeclaredParameter from)
    {
        var expected = Description(declared.Type) ?? declared.Written;
        var source = from.Type.Spelling.Because is { } because
            ? $"which gives {from.Type}, as {because}"
            : $"which {(from.FoundBy is { } found ? $"{found} has found to be" : "is declared")} {from.Written}";
        var message = $"{function}: {declared.Name} must be {expected}, but was given {Blame.ShownWithin(given, 60)}, {source}"
            + Differs(from.Type, declared.Type);
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic("Wrong type")
            {
                Headline = Differs(from.Type, declared.Type).Length > 0
                    ? null : Headlines.MustBe(declared.Name, declared.Type, Description(declared.Type)),
                Primary = new Label(default, from.Type.Spelling.Because is { } why
                    ? $"{why}, so this gives {from.Type}, not {expected}"
                    : from.FoundBy is { } finder ? $"{finder} has found this to be {from.Written}" : $"this is declared {from.Written}"),
                Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{declared.Name} is declared here")] : [],
                Text = message,
                Hint = from.FoundBy is { } test
                    ? $"Give {declared.Name} a value that fits, or change the {(test == "matches?" ? "test" : "pattern")}."
                    : ConvertingNumber(declared.Type, from.Type, given.Position)?.Hint
                        ?? $"Give {declared.Name} a value that fits, or change one of the declared types.",
                Fixes = ConvertingNumber(declared.Type, from.Type, given.Position)?.Fixes ?? []
            }
        };
    }
}
