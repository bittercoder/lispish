using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lispish;

public sealed partial class Evaluator
{
    internal static ClosureValue MakeClosure(
        string? name, List parameters, List body, Environment env, SourcePosition at)
    {
        if (body.IsEmpty) throw new EvalException("A function needs at least one body expression", at);
        var doc = TakeDoc(ref body);
        // The macros of the language mark a function that they wrap the program's code in, which recur passes over.
        var isHelper = doc == HelperMark;
        if (isHelper) doc = null;
        (parameters, body) = DestructureParameters(parameters, body, at);

        var names = ImmutableArray.CreateBuilder<string>(parameters.Count);
        var defaults = ImmutableArray.CreateBuilder<SExprBase?>(parameters.Count);
        var (optional, keys, rest) = (0, 0, false);
        var section = Section.Required;
        var index = -1;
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
            var written = parameter;
            if (section is Section.Optional or Section.Key && parameter is List pair)
            {
                var described = section == Section.Key && OptionNotes.IsDescribed(pair);
                if (pair.Count != 2 && !described)
                    throw section == Section.Key
                        ? BadOption(pair)
                        : new EvalException("A parameter with a default must be (name default)", pair.Position);
                (written, fallback) = (pair[0], pair[1]);
                // A described option that defaults to nil is shown as one with no default.
                if (described && fallback.ToSyntax() == "nil") fallback = null;
            }

            if (written is not Symbol { Package: null } symbol)
                throw TypedParameter(parameter, env)
                    ?? new EvalException($"Parameters must be symbols, got {parameter.ToSyntax()}", parameter.Position);
            if (names.Contains(symbol.Name))
                throw DuplicateParameter($"Duplicate parameter: {symbol.Name}", symbol, parameters);
            RequireBindable(symbol, env);
            names.Add(symbol.Name);
            defaults.Add(fallback);
            if (section == Section.Optional) optional++;
            else if (section == Section.Key) keys++;
        }

        return new ClosureValue(name, names.DrainToImmutable(), [..body], env)
        {
            IsHelper = isHelper, IsVariadic = rest, OptionalCount = optional, KeyCount = keys, Defaults = defaults.DrainToImmutable(), Doc = OptionNotes.AddTo(doc, parameters)
        };
    }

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

    private enum Section { Required, Optional, Key, Rest }

    // (a & more): "&" says that the parameter after it takes any remaining arguments.
    internal static bool IsRestMarker(SExprBase parameter) => parameter is Symbol { Package: null, Name: "&" or "&body" };

    // Any word that starts with "&" is a marker, so that a mistaken one is not taken for a parameter name.
    private static bool IsMarker(SExprBase parameter) => parameter is Symbol { Package: null, Name: ['&', ..] };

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
        var required = closure.Required;
        var positional = required + closure.OptionalCount;
        if (args.Length < required || (!closure.TakesMore && args.Length > positional))
            throw WrongArity(closure, args.Length, at, call);

        closure.Deprecated.Value?.Invoke(at);
        var scope = new Environment(closure.Environment)
        {
            Frame = closure.IsLambda ? Frame.Lambda : Frame.Call, Closure = closure, Call = call, CalledAt = at
        };
        if (required == closure.Parameters.Length
            && scope.TryHold(ImmutableCollectionsMarshal.AsArray(closure.Parameters)!, givesArguments ? args : [..args]))
            return scope;

        for (var i = 0; i < required; i++) scope.Bind(closure.Parameters[i], args[i]);
        for (var i = required; i < positional; i++)
            scope.Bind(closure.Parameters[i], i < args.Length ? args[i] : DefaultOf(closure, i, scope));
        if (closure.IsVariadic)
            scope.Bind(closure.Parameters[positional], new List(args.Length > positional ? args[positional..] : []));
        if (closure.KeyCount > 0)
            BindKeys(closure, args.Length > positional ? args[positional..] : [], scope, at, call);
        return scope;
    }

    private SExprBase DefaultOf(ClosureValue closure, int index, Environment scope) =>
        closure.Defaults[index] is { } expression ? Eval(expression, scope) : NilValue.Instance;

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

    // As the call wrote it, which may be through an alias, such as f/join for join.
    private static string CalledName(ClosureValue closure, List? call) =>
        closure.Name is not { } name ? "the function"
        : call?.First is Symbol { Name: var written } && written.EndsWith("/" + name, StringComparison.Ordinal) ? written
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
        ClosureValue closure, SExprBase[] pairs, Environment scope, SourcePosition at, List? call)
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
            scope.Bind(closure.Parameters[i],
                given.TryGetValue(closure.Parameters[i], out var value) ? value : DefaultOf(closure, i, scope));
    }
}
