using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lispish;

public sealed partial class Evaluator
{
    // The rules that a declaration makes between arguments. Apart from MakeClosure, so that a function with no
    // declaration allocates nothing for the lambda here.
    private IReadOnlyList<ArgumentRule>? ReadRules(List declaration, ImmutableArray<string>.Builder names, int required, int restAt,
        ImmutableArray<DeclaredParameter?>.Builder? declared, IReadOnlyList<string>? typeVariables, string? name) =>
        DeclaredRules.Read(declaration,
            [.. names.Select((n, i) => (n.TrimEnd(), MayBeLeftOut: i >= required, IsRest: i == restAt))], typeVariables ?? [],
            parameter => declared?.FirstOrDefault(d => d?.Name == parameter)?.Type is { } type && ChoicesOf(type) is { } values ? (values, TakesEnum(type)) : null,
            name ?? "the function");

    // Without running, the types written are read but their names are not looked up, and defaults are not judged.
    internal ClosureValue MakeClosure(
        string? name, List parameters, List body, Environment env, SourcePosition at, bool running = true,
        Func<Symbol, TypeExpr>? named = null, IReadOnlyList<string>? typeVariables = null,
        Func<string, Constraint?>? constraints = null)
    {
        if (MisplacedReturns(parameters) is { } misplaced) throw misplaced;
        var doc = TakeDoc(ref body);
        var result = TakeReturns(ref body);
        if (body.IsEmpty) throw new EvalException("A function needs at least one body expression", at);
        if (result is not null) doc ??= TakeDoc(ref body);

        // The macros of the language mark a function that they wrap the program's code in, which recur passes over.
        var isHelper = doc == HelperMark;
        if (isHelper) doc = null;
        var declaration = TakeDeclaration(ref body, env);
        var variables = TypeVariablesOf(typeVariables, declaration);
        var annotated = parameters;
        (parameters, var written) = SplitTypes(parameters);
        var shownParameters = parameters;
        (parameters, body) = DestructureParameters(parameters, body, at);

        var names = ImmutableArray.CreateBuilder<string>(parameters.Count);
        var defaults = ImmutableArray.CreateBuilder<SExprBase?>(parameters.Count);
        var declared = written is null ? null : ImmutableArray.CreateBuilder<DeclaredParameter?>(parameters.Count);
        var (optional, keys, rest) = (0, 0, false);
        var section = Section.Required;
        var index = -1;
        var originals = written is null ? null : annotated.ToArray();
        foreach (var parameter in parameters)
        {
            index++;
            if (IsMarker(parameter) && parameter is Symbol marker)
            {
                if (IsRestMarker(parameter))
                {
                    if (section == Section.Key) throw RestAfterKeys(marker.Position);
                    var keysFollow = index + 2 < parameters.Count && parameters[index + 2] is Symbol { Package: null, Name: "&key" };
                    if (rest || index != parameters.Count - 2 && !keysFollow) throw BadRestMarker(parameter.Position);
                    (rest, section) = (true, Section.Rest);
                    continue;
                }

                var next = index + 1 < parameters.Count ? parameters[index + 1] : null;
                section = marker.Name switch
                {
                    "&optional" when section == Section.Optional => throw new EvalException("Duplicate &optional", marker.Position),
                    "&optional" when section != Section.Required => throw new EvalException("&optional must come before & and &key", marker.Position),
                    "&optional" => Section.Optional,
                    "&key" when section == Section.Key => throw new EvalException("Duplicate &key", marker.Position),
                    "&key" => Section.Key,
                    _ => throw new EvalException($"Unknown parameter marker: {marker.Name}", marker.Position)
                };
                if (next is null || IsMarker(next))
                    throw new EvalException($"{marker.Name} must be followed by a parameter", marker.Position);
                continue;
            }

            SExprBase? fallback = null;
            var bare = parameter;
            var typed = written?[index];
            if (section is Section.Optional or Section.Key && parameter is List pair)
            {
                var described = (section == Section.Key || typed is not null) && OptionNotes.IsDescribed(pair);
                if (pair.Count != 2 && !described)
                    throw section == Section.Key
                        ? BadOption(pair)
                        : new EvalException("A parameter with a default must be (name default)", pair.Position);
                (bare, fallback) = (pair[0], pair[1]);
                // A described option that defaults to nil is shown as one with no default.
                if (described && fallback.ToSyntax() == "nil") fallback = null;
            }

            if (bare is not Symbol { Package: null } symbol)
                throw TypedParameter(parameter, env)
                    ?? new EvalException($"Parameters must be symbols, got {parameter.ToSyntax()}", parameter.Position);
            if (names.Contains(symbol.Name))
                throw DuplicateParameter($"Duplicate parameter: {symbol.Name}", symbol, parameters);
            RequireBindable(symbol, env);
            names.Add(symbol.Name);
            defaults.Add(fallback);
            DeclaredParameter? type = null;
            if (typed is not null)
            {
                type = ReadDeclared(symbol.Name.TrimEnd(), typed, symbol, env, running, named, variables, constraints);
                if (section is Section.Optional or Section.Key && fallback is null or NilValue) type = Nullable(type);
                type = Admitting(type, originals![index], running ? env : null);
                if (running && fallback is not null && TypeSyntax.IsLiteral(fallback) && !Fits(fallback, type.Type, env, fallback.Position))
                    throw WrongDefault(name ?? "the function", type, fallback, fallback.Position);
            }

            declared?.Add(type);
            if (section == Section.Optional) optional++;
            else if (section == Section.Key) keys++;
        }

        var required = names.Count - optional - keys - (rest ? 1 : 0);
        // Only rules between arguments are left to look at when it is called.
        var rules = declaration is null || declaration.Count > 1 && declaration.Rest.All(DeclaredRules.IsPure)
            ? null
            : ReadRules(declaration, names, required, rest ? required + optional : -1, declared, typeVariables, name);

        var returns = result is null ? null : ReadDeclared(TheResult, result, result, env, running, named, variables);
        if (returns?.Type.Spelling.Match is { } match)
        {
            var taken = names.Select(n => n.TrimEnd()).ToList();
            var matched = taken.IndexOf(match.Parameter);
            match.Check(result!, taken, matched < 0 || declared is null ? null : declared[matched]?.Type, name ?? "the function");
        }

        var closure = new ClosureValue(name, names.DrainToImmutable(), [..body], env)
        {
            DeclaredPure = declaration?.Rest.Any(DeclaredRules.IsPure) == true,
            Rules = rules,
            IsHelper = isHelper, IsVariadic = rest, OptionalCount = optional, KeyCount = keys, Defaults = defaults.DrainToImmutable(), Doc = OptionNotes.AddTo(doc, (shownParameters, written), annotated),
            Types = declared is null ? null : new ParameterTypes(declared.DrainToImmutable(), env),
            Returns = returns,
            TypeVariables = typeVariables ?? []
        };
        if (running && closure.DeclaredPure) RequirePure(closure);
        return closure;
    }

    // Each variable with what a where-type holds it to.
    private static Dictionary<string, TypeExpr>? TypeVariablesOf(IReadOnlyList<string>? names, List? declaration) =>
        names is not { Count: > 0 }
            ? null
            : names.ToDictionary(n => n, TypeExpr (n) => new TypeVariable(n)
            {
                Constraints = declaration is null ? [] : [.. declaration.Rest.OfType<List>()
                    .Where(r => r is { Count: 3, First: Symbol { Name: "where-type" } } && r[1] is Symbol of && of.Name == n)
                    .Select(r => r[2].ToSyntax())]
            }, StringComparer.Ordinal);

    // Takes the (declare rule...) off the start of a body.
    private static List? TakeDeclaration(ref List body, Environment env)
    {
        if (env.TryLookup("declare", out _)) return null;
        var declaration = DeclaredRules.IsDeclaration(body.First) ? (List)body.First : null;
        foreach (var later in body.Rest)
            if (DeclaredRules.IsDeclaration(later))
                throw new EvalException("declare: it comes before the rest of the body", later.Position)
                {
                    Explain = _ => new Diagnostic("Declaration out of place")
                    {
                        Primary = new Label(default, "this is after other code"),
                        Hint = "Put one declare first in the body, after the doc string, with every rule in it."
                    }
                };
        if (declaration is null) return null;
        body = body.Rest;
        if (body.IsEmpty)
            throw new EvalException("declare: the function has no body after its declaration", declaration.Position)
            {
                Explain = _ => new Diagnostic("Missing body")
                {
                    Primary = new Label(default, "nothing follows this"),
                    Hint = "Write what the function does after the declaration."
                }
            };
        return declaration;
    }

    private static readonly ConditionalWeakTable<List, Tuple<List, SExprBase?[]?>> Annotated = [];

    // The parameters without their ":type T", and each type that was written, by the parameter's place; null if none was.
    internal static (List Parameters, SExprBase?[]? Types) SplitTypes(List parameters)
    {
        var any = false;
        var defaulted = false;
        for (var rest = parameters; !any && !rest.IsEmpty; rest = rest.Rest)
        {
            defaulted |= rest.First is Symbol { Name: "&optional" or "&key" };
            any = IsAnnotated(rest.First, defaulted) || HasMeta(rest.First, defaulted);
        }

        if (!any) return (parameters, null);

        // The same list each time, as what is made of it is kept by which list it is.
        var (split, types) = Annotated.GetValue(parameters, static written =>
        {
            var found = written.ToArray();
            var types = new SExprBase?[found.Length];
            var defaulted = false;
            for (var i = 0; i < found.Length; i++)
            {
                defaulted |= found[i] is Symbol { Name: "&optional" or "&key" };
                if (HasMeta(found[i], defaulted)) found[i] = MetaClause.Strip(found[i]).Bare;
                if (IsAnnotated(found[i], defaulted))
                    (found[i], types[i]) = TypeSyntax.Split((List)found[i]);
            }
            return Tuple.Create(BindingList.Build(found, written.Position), types.Any(t => t is not null) ? types : null);
        });
        return (split, types);
    }

    // (name (:meta m)) after &optional or &key has a default that reads a key of a map.
    private static bool HasMeta(SExprBase parameter, bool defaulted) =>
        MetaClause.Strip(parameter).Clause is not null && !(defaulted && parameter is List { Count: 2 });

    // Where a parameter may have a default, (name :type) and (name :type "description") are ones whose default is the
    // keyword :type, as a string is no type.
    internal static bool IsAnnotated(SExprBase parameter, bool defaulted) =>
        TypeSyntax.IsAnnotated(parameter)
        && !(defaulted && parameter is List list && TypeSyntax.IsTypeKeyword(list[1])
            && (list.Count == 2 || list is { Count: 3 } && list[2] is StringValue));

    private static EvalException BadOption(List option) =>
        new("A &key parameter with a default must be (name default) or (name default \"description\")", option.Position)
        {
            Explain = _ => new Diagnostic("Bad parameter")
            {
                Primary = new Label(default, "this is not a parameter with a default"),
                Hint = "Write its name, its default and, if you like, a string that describes it, as in (port 80 \"the port\")."
            }
        };

    private static readonly ConditionalWeakTable<List, Tuple<List, List, List>> Destructured = [];

    // A parameter written as a pattern is replaced by a name, and the body by a let that takes its value apart.
    private static (List Parameters, List Body) DestructureParameters(List parameters, List body, SourcePosition at)
    {
        // Only a parameter before &optional and &key can be a pattern.
        var any = false;
        for (var rest = parameters; !rest.IsEmpty && rest.First is not Symbol { Name: "&optional" or "&key" }; rest = rest.Rest)
            any |= Destructuring.IsPattern(rest.First);
        if (!any) return (parameters, body);

        // The same parameters are written out once. A body that was rebuilt is wrapped again.
        if (Destructured.TryGetValue(parameters, out var known) && ReferenceEquals(known.Item1, body))
            return (known.Item2, known.Item3);

        var names = new System.Collections.Generic.List<SExprBase>(parameters.Count);
        var bindings = new System.Collections.Generic.List<SExprBase>();
        var bound = new HashSet<string>();
        var (previous, index, patterns) = (default(SExprBase), 0, true);
        foreach (var parameter in parameters)
        {
            patterns &= parameter is not Symbol { Name: "&optional" or "&key" };
            foreach (var name in Destructuring.Names(parameter))
                if (name.Name != "_" && !bound.Add(name.Name))
                    throw Destructuring.BoundTwice(name);

            if (!patterns || !Destructuring.IsPattern(parameter))
            {
                names.Add(parameter);
            }
            else
            {
                // The index tells apart two patterns that are written the same.
                var whole = new Symbol($"{parameter.ToSyntax()}{new string(' ', index)}") { Position = parameter.Position };
                names.Add(whole);
                bindings.Add(parameter);
                bindings.Add(parameter is MapValue && previous is not null && IsRestMarker(previous)
                    ? BindingList.Build([new Symbol("%pattern-options"), whole], parameter.Position)
                    : whole);
            }

            (previous, index) = (parameter, index + 1);
        }

        var let = BindingList.Build(
            [new Symbol("let"), VectorValue.Of(bindings) with { Position = parameters.Position }, .. body], at);
        var made = Tuple.Create(body, BindingList.Build(CollectionsMarshal.AsSpan(names), parameters.Position),
            BindingList.Build([let], let.Position));
        Destructured.AddOrUpdate(parameters, made);
        return (made.Item2, made.Item3);
    }

    private const string HelperMark = "%helper";

    /// <summary>
    /// A string at the start of a body is its doc if more follows it, as in Clojure; a body of the string alone
    /// returns it. The body is left without the doc.
    /// </summary>
    internal static string? TakeDoc(ref List body)
    {
        if (body.Count < 2 || body.First is not StringValue doc) return null;
        body = body.Rest;
        return doc.Value;
    }

    // The T of ":returns T" at the start of a body, which is left without them; null if there is none.
    internal static SExprBase? TakeReturns(ref List body)
    {
        if (body.Count < 2 || body.First is not KeywordValue { Name: "returns" }) return null;
        var type = body.Rest.First;
        body = body.Rest.Rest;
        return type;
    }

    /// <summary>The refusal of a ":returns T" that is written among the parameters, or null where there is none.</summary>
    internal static EvalException? MisplacedReturns(List parameters)
    {
        var items = parameters.ToArray();
        // After :type or :meta the word is what they take.
        var at = Array.FindIndex(items, item => item is KeywordValue { Name: "returns" });
        if (at < 0 || at > 0 && items[at - 1] is KeywordValue { Name: "type" or "meta" }) return null;

        var marker = items[at].Position;
        var type = at + 1 < items.Length ? items[at + 1] : null;
        var written = type is null ? ":returns" : $":returns {type.ToSyntax()}";
        return new EvalException($":returns goes after the parameters, got {written} among them", marker)
        {
            Explain = _ => new Diagnostic("Return type among the parameters")
            {
                Primary = new Label(default, "this is inside the [ ]"),
                Hint = type is null
                    ? "Write :returns and its type after the ], as in [a b] :returns Integer."
                    : $"Write it after the ]: [...] {written}.",
                Fixes = type is not null && FixEdits.MoveOut(parameters.Position, marker, type.Position,
                    $"Move {written} after the parameters",
                    // With a parameter after it, the type may have been meant to be that one's.
                    at + 2 == items.Length ? Confidence.Certain : Confidence.Likely) is { } fix
                    ? [fix] : []
            }
        };
    }

    private enum Section { Required, Optional, Key, Rest }

    // (a & more): "&" says that the parameter after it takes any remaining arguments.
    internal static bool IsRestMarker(SExprBase parameter) => parameter is Symbol { Package: null, Name: "&" or "&body" };

    // The parameters that arguments pair with by place, which are those before &, less the other markers.
    internal static IEnumerable<SExprBase> ByPlace(IEnumerable<SExprBase> parameters) =>
        parameters.TakeWhile(p => !IsRestMarker(p)).Where(p => !IsMarker(p));

    // Any word that starts with "&" is a marker, so that a mistaken one is not taken for a parameter name.
    internal static bool IsMarker(SExprBase parameter) => parameter is Symbol { Package: null, Name: ['&', ..] };

    internal static EvalException UnknownMarker(Symbol marker) =>
        new($"Unknown parameter marker: {marker.Name}", marker.Position);

    private static EvalException RestAfterKeys(SourcePosition at) =>
        new("& must come before &key", at)
        {
            Explain = _ => new Diagnostic("Parameters out of order")
            {
                Primary = new Label(default, "this comes after &key"),
                Hint = "Write & and its name before &key, as in [frame & options &key title]."
            }
        };

    internal static EvalException BadRestMarker(SourcePosition at) =>
        new("& must be followed by exactly one parameter name", at);

    // A new scope, inside the one the function was created in, with the parameters bound to the arguments. With
    // givesArguments, the scope keeps the array and writes to it, so the caller must not read or write it again.
    private Environment Bind(
        ClosureValue closure, SExprBase[] args, SourcePosition at, List? call = null, bool givesArguments = false)
    {
        if (closure.Held.Value is { } held)
        {
            var passed = args;
            args = AdmitHeld(held, args, call, at);
            givesArguments |= !ReferenceEquals(args, passed);
        }

        var required = closure.Required;
        var positional = required + closure.OptionalCount;
        if (args.Length < required || (!closure.TakesMore && args.Length > positional))
            throw WrongArity(closure, args.Length, at, call);

        // A default, a named argument or a rule may refuse the call after the arguments have been checked, so claims wait.
        var plan = (closure.OptionalCount > 0 || closure.KeyCount > 0 || closure.Rules is not null) && closure.Types is { } asked && AnyHoldsCell(asked.Each)
            ? new ClaimPlan()
            : null;
        if (closure.Types is { } types)
        {
            var bound = CheckArguments(closure, types, args, call, at, plan);
            // The caller's array is kept by the scope only where nothing was converted.
            (args, givesArguments) = (bound, givesArguments || !ReferenceEquals(bound, args));
        }

        closure.Deprecated.Value?.Invoke(at);
        var scope = new Environment(closure.Environment)
        {
            Frame = closure.IsLambda ? Frame.Lambda : Frame.Call, Closure = closure, Call = call, CalledAt = at
        };
        if (required == closure.Parameters.Length && closure.Rules is null
            && scope.TryHold(ImmutableCollectionsMarshal.AsArray(closure.Parameters)!, givesArguments ? args : [..args]))
            return scope;

        for (var i = 0; i < required; i++) scope.Bind(closure.Parameters[i], args[i]);
        for (var i = required; i < positional; i++)
            scope.Bind(closure.Parameters[i], i < args.Length ? args[i] : DefaultOf(closure, i, scope, plan));
        if (closure.IsVariadic)
            scope.Bind(closure.Parameters[positional], new List(args.Length > positional ? args[positional..] : []));
        if (closure.KeyCount > 0)
            BindKeys(closure, args.Length > positional ? args[positional..] : [], scope, at, call, plan);
        if (closure.Rules is not null) CheckRules(closure, args, scope, at, call);
        if (plan is not null) Commit(plan, CalledName(closure, call), at);
        return scope;
    }

    private static void CheckRules(ClosureValue closure, SExprBase[] args, Environment scope, SourcePosition at, List? call)
    {
        var positional = closure.Required + closure.OptionalCount;
        int IndexOf(string name)
        {
            for (var i = 0; i < closure.Parameters.Length; i++)
                if (closure.Parameters[i].AsSpan().TrimEnd().SequenceEqual(name))
                    return i;
            return -1;
        }

        bool IsKey(string name) => IndexOf(name) >= closure.FirstKeyIndex;

        // Where the keyword or the argument of a parameter is, among the arguments.
        int? Given(string name)
        {
            var index = IndexOf(name);
            if (index >= closure.FirstKeyIndex)
            {
                for (var i = positional; i + 1 < args.Length; i += 2)
                    if (args[i] is KeywordValue keyword && keyword.Name == name)
                        return i;
                return null;
            }

            return index < args.Length ? index : null;
        }

        // A named argument is converted as it is bound, and not among the arguments.
        SExprBase? ValueOf(string name) =>
            Given(name) is { } place && !IsKey(name) ? args[place]
            : scope.TryLookup(closure.Parameters[IndexOf(name)], out var bound) ? bound : null;

        bool IsGiven(string name) => Given(name) is not null;
        if (RuleCheck.Of(closure.Rules!, IsGiven, ValueOf, complete: true).FirstOrDefault() is not { } broken) return;
        var written = default(SourcePosition);
        if (Given(broken.Name) is { } place)
            written = WrittenAt(call, args.Length, IsKey(broken.Name) && broken.Rule.Kind == RuleKind.Limit ? place + 1 : place);
        throw RuleCheck.Error(CalledName(closure, call), broken, IsKey, IsGiven, ValueOf, written, at);
    }

    private SExprBase DefaultOf(ClosureValue closure, int index, Environment scope, ClaimPlan? plan)
    {
        if (closure.Defaults[index] is not { } expression) return NilValue.Instance;
        // A default that runs code may write to an argument's container, which has to have its type by then.
        if (plan is not null && expression is List) Commit(plan, closure.Name ?? "the function", expression.Position);
        var value = Eval(expression, scope);
        if (closure.Types?.Each[index] is not { } declared) return value;
        return TryAdmit(closure.Name ?? "the function", declared, value, closure.Types.Scope, expression.Position, out var bound,
            converts: false, out _, plan: plan)
            ? bound
            : throw WrongDefault(closure.Name ?? "the function", declared, value, expression.Position);
    }

    private static EvalException UnknownKeyword(
        ClosureValue closure, string keyword, string[] known, List? call, SourcePosition at)
    {
        var name = CalledName(closure, call);
        return new EvalException(UnknownKeywordMessage(name, keyword, known), at)
        {
            Explain = _ => UnknownKeywordDiagnostic(name, keyword, known, WrittenKeyword(call, keyword), closure.DefinedAt)
        };
    }

    // What is said of a keyword that a function does not take, both when it runs and before.
    internal static string UnknownKeywordMessage(string name, string keyword, string[] known) =>
        $"{name}: unknown keyword :{keyword}; it takes {string.Join(", ", known.Select(k => ":" + k))}";

    internal static Diagnostic UnknownKeywordDiagnostic(
        string name, string keyword, string[] known, SourcePosition written, SourcePosition definedAt)
    {
        var keywords = known.Select(k => ":" + k).ToList();
        var near = Suggest.Similar(keyword, known).Select(k => ":" + k).ToList();
        return new Diagnostic("Unknown keyword")
        {
            Primary = new Label(written, $"{name} has no :{keyword} keyword"),
            Secondary = definedAt.IsKnown ? [new Label(definedAt, $"{name} takes {string.Join(", ", keywords)}")] : [],
            Hint = Suggest.DidYouMean(near) ?? (keywords.Count == 1
                ? $"Its only keyword is {keywords[0]}."
                : $"Its keywords are {Suggest.Join(keywords)}."),
            Fixes = written.IsKnown ? FixEdits.Renames(written, ":" + keyword, near) : []
        };
    }

    // Where the keyword was written last, if it was written in the call.
    private static SourcePosition WrittenKeyword(List? call, string keyword) =>
        call?.Rest.LastOrDefault(item => item is KeywordValue k && k.Name == keyword)?.Position ?? default;

    // Where the value of a keyword was written, if it was written in the call.
    private static SExprBase? WrittenValue(List? call, string keyword)
    {
        for (var rest = call?.Rest; rest is { IsEmpty: false }; rest = rest.Rest)
            if (rest.First is KeywordValue k && k.Name == keyword && !rest.Rest.IsEmpty)
                return rest.Rest.First;
        return null;
    }

    // As the call wrote it, which may be through an alias, such as f/join for join.
    internal static string CalledName(ClosureValue closure, List? call) =>
        closure.Name is not { } name ? "the function"
        : call?.First is Symbol { Name: var written } && written.Length > name.Length
          && written[^(name.Length + 1)] == '/' && written.EndsWith(name, StringComparison.Ordinal) ? written
        : name;

    // Where one of the pairs was written, if the call ends in them as they were written, as one through spawn need not.
    private static SourcePosition WrittenArgument(List? call, int pairs, int index) =>
        call is not null && call.Rest.Count() - pairs is var before and >= 0
            ? call.Rest.Skip(before + index).First().Position
            : default;

    private static EvalException NotAKeyword(
        string name, SExprBase given, string[] known, SourcePosition written, SourcePosition at) =>
        new($"{name}: expected a keyword, got {given.ToSyntax()}", at)
        {
            Explain = _ =>
            {
                var keywords = known.Select(k => ":" + k).ToList();
                return new Diagnostic("Missing keyword")
                {
                    Primary = new Label(written, "this needs a keyword before it"),
                    Hint = keywords.Count == 1
                        ? $"Name it, with {keywords[0]}."
                        : $"Name it, with one of {Suggest.Join(keywords)}."
                };
            }
        };

    private static EvalException GivenTwice(string name, string keyword, List? call, SourcePosition at) =>
        new(GivenTwiceMessage(name, keyword), at)
        {
            Explain = _ => GivenTwiceDiagnostic(keyword, WrittenKeyword(call, keyword))
        };

    internal static string GivenTwiceMessage(string name, string keyword) => $"{name}: keyword :{keyword} given twice";

    internal static Diagnostic GivenTwiceDiagnostic(string keyword, SourcePosition written) => new("Written twice")
    {
        Primary = new Label(written, $":{keyword} is already given"),
        Hint = $"Write :{keyword} once."
    };

    private static EvalException MissingValue(string name, string keyword, List? call, SourcePosition at) =>
        new($"{name}: :{keyword} has no value", at)
        {
            Explain = _ => new Diagnostic("Missing value")
            {
                Primary = new Label(WrittenKeyword(call, keyword), "this option has no value"),
                Hint = $"Write a value after :{keyword}."
            }
        };

    // The arguments after the positional ones are :name value pairs.
    private void BindKeys(
        ClosureValue closure, SExprBase[] pairs, Environment scope, SourcePosition at, List? call, ClaimPlan? plan)
    {
        var name = CalledName(closure, call);
        var first = closure.FirstKeyIndex;
        var known = closure.Parameters[first..];
        var given = new Dictionary<string, SExprBase>();
        for (var i = 0; i < pairs.Length; i += 2)
        {
            if (pairs[i] is not KeywordValue keyword)
                throw NotAKeyword(name, pairs[i], known.ToArray(), WrittenArgument(call, pairs.Length, i), at);
            if (!known.Contains(keyword.Name))
                throw UnknownKeyword(closure, keyword.Name, known.ToArray(), call, at);
            if (i + 1 == pairs.Length)
                throw MissingValue(name, keyword.Name, call, at);
            if (!given.TryAdd(keyword.Name, pairs[i + 1]))
                throw GivenTwice(name, keyword.Name, call, at);
        }

        for (var i = first; i < closure.Parameters.Length; i++)
        {
            var parameter = closure.Parameters[i];
            if (!given.TryGetValue(parameter, out var value)) value = DefaultOf(closure, i, scope, plan);
            else if (closure.Types is { } types && types.Each[i] is { } declared)
            {
                // Finding what was written walks the call, so it is only done where it is needed.
                var written = Mismatch.HasShape(declared.Type) ? WrittenValue(call, parameter) : null;
                var passing = value;
                value = TryAdmit(name, declared, value, types.Scope, at, out var bound, converts: true, out var tried, plan: plan,
                    written: plan is null || !HoldsCell(declared.Type) ? default : WrittenValue(call, parameter)?.Position ?? default)
                    ? bound
                    : throw Unconverted(name, declared.Name, declared, value, tried, WrittenValue(call, parameter), at)
                        ?? WrongArgument(name, declared, AsChecked(value, tried), types.Scope,
                            WrittenValue(call, parameter), at);
                if (UnknownKey(name, declared, written, at) is { } unknown) throw unknown;
                NotePassed(value, passing, WrittenValue(call, parameter)?.Position ?? default);
            }
            scope.Bind(parameter, value);
        }
    }
}
