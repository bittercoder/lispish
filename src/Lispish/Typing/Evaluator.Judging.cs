using System.Collections.Immutable;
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
    internal EvalException? UnfitResult(ClosureValue closure, SExprBase last) =>
        closure.Returns is { } returns
            ? Judged(closure.Name ?? "the function", TheResult, returns, last, last.Position,
                () => WrongResult(closure.Name ?? "the function", returns, last, last.Position))
            : null;

    /// <summary>
    /// The error of a function given for a parameter that takes another number of arguments than it is called with, or
    /// null. Named parameters are not judged.
    /// </summary>
    internal static EvalException? UnfitArity(string function, DeclaredParameter declared, FunctionType asked,
        SExprBase given, IEnumerable<SExprBase> parameters)
    {
        int required = 0, optional = 0;
        var isOptional = false;
        var isVariadic = false;
        foreach (var parameter in parameters)
            if (parameter is Symbol { Name: "&key" }) return null;
            else if (parameter is Symbol { Name: "&optional" }) isOptional = true;
            else if (parameter is Symbol { Name: "&" }) isVariadic = true;
            else if (isVariadic) break;
            else if (isOptional) optional++;
            else required++;

        var called = asked.Parameters.Count;
        if (called >= required && (isVariadic || called <= required + optional)) return null;
        static string Count(int n) => n == 1 ? "1 argument" : $"{n} arguments";
        var named = given is Symbol symbol ? symbol.Name : "this function";
        var takes = isVariadic ? $"at least {Count(required)}"
            : optional > 0 ? $"{required} to {required + optional} arguments"
            : Count(required);
        var message = $"{function}: {declared.Name} must be {declared.Written}, but {named} takes {takes}, not {called}";
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic("Wrong number of parameters")
            {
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
        Func<SExprBase, DeclaredParameter?> declaredAs, Func<Symbol, bool> isLanguage)
    {
        if (closure.Types is not { } types) yield break;
        var name = CalledName(closure, call);
        foreach (var (index, argument) in Placed(closure, call))
            if (types.Each[index] is { } declared && Unfit(name, declared, argument, call, declaredAs, isLanguage) is { } wrong)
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

    /// <summary>The error of a rule that a call, as it is written, breaks, or null.</summary>
    internal static EvalException? BrokenRule(CallSignature signature, List call)
    {
        var arguments = call.Rest.ToArray();
        if (!signature.Accepts(arguments.Length)) return null;
        var written = RuleCheck.Written(signature, arguments, a => (a as KeywordValue)?.Name, out var fits);
        if (!fits) return null;

        bool Given(string name) => written.ContainsKey(name);
        SExprBase? ValueOf(string name) => RuleCheck.ValueOf(signature, written, name, complete: true);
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
        Func<string, Constraint?>? constraints = null)
    {
        try
        {
            var declared = ReadDeclared(name.Name, type, name, _global, running: false, named, constraints: constraints);
            return Judged("def", declared.Name, declared, value, value.Position,
                () => WrongDefinition(name, declared, value, value));
        }
        catch (EvalException)
        {
            return null;
        }
    }

    // What is said of a literal, or of a map or vector that is written out, that the type refuses.
    private static EvalException? Judged(string name, string subject, DeclaredParameter declared, SExprBase code,
        SourcePosition at, Func<EvalException> whole)
    {
        if (!TypeSyntax.IsLiteral(code) && code is not (MapValue or VectorValue or SetValue)) return null;
        Mismatch? found;
        using var reading = EditorLimits.Reading();
        try
        {
            found = Mismatch.Find(code, declared.Type, written: true, passes: null);
        }
        catch (Exception e) when (e is EvalException or InvalidCastException or ArgumentException or RegexMatchTimeoutException)
        {
            // A bound that is not written out, or a pattern that is not one, is left to running.
            return null;
        }

        if (found is null) return null;
        if (found is { Trouble: Trouble.Wrong, Path.Count: 0 }) return whole();
        var position = found.PositionIn(code, out var reached);
        return Inside(name, subject, declared, found, position.IsKnown ? position : at, reached && position.IsKnown);
    }

    // A test that was written is not run, so it is taken to pass.
    private static bool IsRefused(SExprBase value, DeclaredParameter declared)
    {
        if (!TypeSyntax.IsLiteral(value)) return false;
        using var reading = EditorLimits.Reading();
        try
        {
            return !TypeRules.Accepts(value, declared.Type);
        }
        catch (Exception e) when (e is EvalException or InvalidCastException or ArgumentException or RegexMatchTimeoutException)
        {
            // A bound that is not written out, or a pattern that is not one, is left to running.
            return false;
        }
    }

    internal static bool NeverBoolean(TypeExpr type) => NeverFits(type, new NamedType("Boolean"));

    // Only between types whose values are never converted, as .NET's conversions are many.
    internal static bool NeverFits(TypeExpr from, TypeExpr to) =>
        IsUnconverted(from) && IsUnconverted(to, numbers: true) && TypeRules.Between(from, to) == Fit.Never;

    private static bool IsUnconverted(TypeExpr type, bool numbers = false) => type switch
    {
        NamedType { Arguments.Count: 0 } named => named.Name is "nil" or "Boolean" or "String" or "Char" or "Keyword"
                or "Symbol" or "Integer" or "Number" or "List" or "Vector" or "Set" or "Map" or "Function"
                or "Atom" or "Agent" or "TRef" or "Chan" or "Pid" or "Ref"
            || numbers && named.Name is "Byte" or "Int16" or "Int32" or "Int64" or "BigInteger" or "Double" or "Decimal",
        UnionType union => union.Choices.All(c => IsUnconverted(c, numbers)),
        _ => false
    };

    /// <summary>The signature of a function of the core library that has types to judge by, or null.</summary>
    internal CallSignature? LibrarySignature(string name) =>
        ValueWithoutRunning(name) is BuiltinFunction or ClosureValue or GenericFunction
        && SignaturesOf(name) is [var signature] && signature.Parameters.Any(p => p.Type is not null)
            ? signature
            : null;

    /// <summary>As <see cref="UnfitArguments(ClosureValue, List, Func{SExprBase, DeclaredParameter}, Func{Symbol, bool})"/>, of a library function.</summary>
    internal IEnumerable<EvalException> UnfitArguments(CallSignature signature, List call,
        Func<SExprBase, DeclaredParameter?> declaredAs, Func<Symbol, bool> isLanguage)
    {
        foreach (var (name, written, argument) in Placed(signature, call))
        {
            var declared = new DeclaredParameter(name, written, written.ToString(), default);
            if (Unfit(signature.Name, declared, argument, call, declaredAs, isLanguage) is { } wrong) yield return wrong;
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

    internal EvalException? Unfit(string function, DeclaredParameter declared, SExprBase given, List call,
        Func<SExprBase, DeclaredParameter?> declaredAs, Func<Symbol, bool> isLanguage) =>
        Judged(function, declared.Name, declared, given, call.Position,
            () => WrongType(function, declared, given, given.Position, call.Position)) is { } wrong ? wrong
        : JudgedItems(function, declared, given, given, declared.Type, [], declaredAs, isLanguage) is { } item ? item
        : declaredAs(given) is { } from
          && (given is VectorValue or SetValue or MapValue
              // What a written collection holds has been judged item by item, so only its kind is left.
              ? Unify.Never(Head(from.Type), Head(declared.Type))
              : given is Symbol or List && Unify.Never(from.Type, declared.Type)
              || given is Symbol or List && from.Type.Because is not null
                  && Unify.Never(Head(from.Type), Head(declared.Type)))
            ? WrongKnown(function, declared, given, from)
            : null;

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

        return known.Why is null ? WrongName(function, declared, given, known) : WrongInferred(function, declared, given, known);
    }

    private static IEnumerable<RecordStaticType> RecordsIn(TypeExpr type) => type switch
    {
        RecordStaticType record => [record],
        NamedType named => named.Arguments.SelectMany(RecordsIn),
        UnionType union => union.Choices.SelectMany(RecordsIn),
        _ => []
    };

    private static TypeExpr InFull(TypeExpr type) => type switch
    {
        RecordStaticType { Module.Length: > 0 } record => new NamedType($"{record.Module}/{record.Name}"),
        NamedType named => new NamedType(named.Name, [.. named.Arguments.Select(InFull)]),
        UnionType union => TypeSubstitution.Union([.. union.Choices.Select(InFull)]),
        _ => type
    };

    // An item of a collection that is written out, or made by one of the language's functions, that no value of its
    // type can be. Literals in [..] and {..} are Judged's to find, which leaves sets, calls and what is worked out.
    private EvalException? JudgedItems(string function, DeclaredParameter declared, SExprBase given, SExprBase code,
        TypeExpr wanted, ImmutableArray<PathStep> path, Func<SExprBase, DeclaredParameter?> declaredAs,
        Func<Symbol, bool> isLanguage)
    {
        foreach (var (step, item, type) in WrittenItems(code, wanted, isLanguage))
        {
            var within = path.Add(step);
            if (JudgedItems(function, declared, given, item, type, within, declaredAs, isLanguage) is { } inner) return inner;
            var found = new Mismatch(Trouble.Wrong, within, item, type);
            var expected = declared with { Type = type, Written = type.ToString() };
            if (TypeSyntax.IsLiteral(item))
            {
                if (!IsRefused(item, expected)) continue;
                return Inside(function, declared.Name, declared, found,
                    item.Position.IsKnown ? item.Position : given.Position, item.Position.IsKnown);
            }

            if (item is Symbol or List && declaredAs(item) is { } from && Unify.Never(from.Type, type))
            {
                var named = expected with { Name = Where(found, declared.Name), At = default };
                return WrongKnown(function, named, item, from);
            }
        }

        return null;
    }

    // What each place of a written collection holds, and the type that is asked of it.
    private static IEnumerable<(PathStep Step, SExprBase Item, TypeExpr Type)> WrittenItems(
        SExprBase code, TypeExpr wanted, Func<Symbol, bool> isLanguage)
    {
        wanted = Mismatch.Held(wanted);

        IEnumerable<(PathStep, SExprBase, TypeExpr)> Sequence(string container, IEnumerable<SExprBase> items) =>
            wanted switch
            {
                NamedType { Arguments: [var item] } named when named.Name == container || named.Name == "Seq" =>
                    // A set has no places to name.
                    items.Select((held, i) => (new PathStep(container == "Set" ? -1 : i), held, item)),
                TupleType tuple when container == "Vector" && items.Count() == tuple.Items.Count =>
                    items.Select((held, i) => (new PathStep(i), held, tuple.Items[i])),
                _ => []
            };

        IEnumerable<(PathStep, SExprBase, TypeExpr)> Entries(IEnumerable<(SExprBase Key, SExprBase Value)> entries) =>
            wanted switch
            {
                NamedType { Name: "Map" or "Seq", Arguments: [var key, var value] } => entries.SelectMany(e =>
                    new[] { (new PathStep(0, e.Key, IsKey: true), e.Key, key), (new PathStep(0, e.Key), e.Value, value) }),
                ShapeType shape => entries.SelectMany(e => shape.Entries
                    .Where(entry => e.Key is KeywordValue keyword && keyword.Name == entry.Key)
                    .Select(entry => (new PathStep(0, e.Key), e.Value, entry.Type))),
                _ => []
            };

        switch (code)
        {
            case VectorValue vector: return Sequence("Vector", vector.Items);
            case SetValue set: return Sequence("Set", set.Items);
            case MapValue map: return Entries(map.Items.Select(e => (e.Key, e.Value)));
            case List { Count: > 1, First: Symbol head } call:
                var made = head.Name switch
                {
                    "list" => "List",
                    "vector" => "Vector",
                    "set" => "Set",
                    "hash-map" => "Map",
                    _ => null
                };
                // A function of the program's may have one of these names.
                if (made is null || !isLanguage(head)) return [];
                var arguments = call.Rest.ToArray();
                // One collection given to set is what holds its items.
                if (made == "Set" && arguments is [var only])
                    return only is VectorValue held ? Sequence("Set", held.Items) : [];
                return made == "Map"
                    // Only the last of a key that is written twice is kept.
                    ? Entries(arguments.Chunk(2)
                        .Where((pair, i) => pair.Length == 2 && !(TypeSyntax.IsLiteral(pair[0])
                            && arguments.Chunk(2).Skip(i + 1).Any(later => later[0].Equals(pair[0]))))
                        .Select(pair => (pair[0], pair[1])))
                    : Sequence(made, arguments);
            default: return [];
        }
    }

    // A container without what it holds, as one case of a match-arg that is a List is never a Map.
    private static TypeExpr Head(TypeExpr type) =>
        type is NamedType { Arguments.Count: > 0 } named ? new NamedType(named.Name) : type;

    private static EvalException WrongInferred(string function, DeclaredParameter declared, SExprBase given, DeclaredParameter from)
    {
        var expected = Description(declared.Type) ?? Unify.Show(declared.Type);
        var message = $"{function}: {declared.Name} must be {expected}, but was given {Blame.ShownWithin(given, 60)}, which is {Inference.Article(from.Written)}";
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic("Wrong type")
            {
                Primary = new Label(default, $"this is {Inference.Article(from.Written)}"),
                Secondary = from.At.IsKnown ? [new Label(from.At, from.Why!)] : [],
                Text = message,
                Hint = $"Give {declared.Name} a value that fits, or change the declared type."
            }
        };
    }

    private static EvalException WrongName(string function, DeclaredParameter declared, SExprBase given, DeclaredParameter from)
    {
        var expected = Description(declared.Type) ?? declared.Written;
        var source = from.Type.Because is { } because
            ? $"which gives {from.Type}, as {because}"
            : $"which {(from.Matched ? "matches? has found to be" : "is declared")} {from.Written}";
        var message = $"{function}: {declared.Name} must be {expected}, but was given {Blame.ShownWithin(given, 60)}, {source}";
        return new EvalException(message, given.Position)
        {
            Explain = _ => new Diagnostic("Wrong type")
            {
                Primary = new Label(default, from.Type.Because is { } why
                    ? $"{why}, so this gives {from.Type}, not {expected}"
                    : from.Matched ? $"matches? has found this to be {from.Written}" : $"this is declared {from.Written}"),
                Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{declared.Name} is declared here")] : [],
                Text = message,
                Hint = from.Matched
                    ? $"Give {declared.Name} a value that fits, or change the test."
                    : $"Give {declared.Name} a value that fits, or change one of the declared types."
            }
        };
    }
}
