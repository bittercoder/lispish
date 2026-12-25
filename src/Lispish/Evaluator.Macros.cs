using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// A macro: a function from the unevaluated arguments of a call to the code to evaluate in its place. Its parameters
/// may take apart a list argument, as <c>(x coll)</c> does.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record MacroValue(string Name, List Parameters, ImmutableArray<SExprBase> Body, Environment Environment)
    : AtomBase
{
    // Told where it is expanded, once it has been deprecated.
    internal Aside<Action<SourcePosition>?> Deprecated { get; init; }

    /// <summary>The leading string of its body, which says what it does; null if it has none.</summary>
    public string? Doc { get; init; }

    /// <summary>Where its parameters were written.</summary>
    internal SourcePosition DefinedAt { get; init; }

    public override string ToSyntax() => $"#<macro {Name}>";
}

public sealed partial class Evaluator
{
    // How many macros may be expanded in place of one another without a function being called.
    private const int MaxExpansions = 10_000;

    // What each call of a macro expanded to, so that a function's body is only expanded once. The macro is kept too:
    // redefining it makes a new value, and calls are then expanded again. A macro that asked awaits? may give different
    // code for a call that can be suspended, so that is kept too.

    // Generation is given where the macro asked awaits?, as a macro defined later may change the answer.
    private sealed record Expansion(MacroValue Macro, SExprBase Code, int? Generation, bool? ForAsync);

    // Where the macro being expanded was called, and whether it has asked awaits?.
    [ThreadStatic] private static Environment? _expandingIn;
    [ThreadStatic] private static bool _expansionAsked;

    // Whether what is being expanded is for EvalAsync, which can wait for more than an await: a using or a load may too.
    [ThreadStatic] private static bool _expandForAsync, _expandingForAsync;

    // (defmacro name (parameter...) body...) binds a macro in the current scope.
    private Symbol EvalDefmacro(List form, Environment env)
    {
        if (form.Count < 4 || form[1] is not Symbol { Package: null } name || form[2] is not List parameters)
            {
            var (wrong, label) = form.Count < 4 ? (null, null)
                : form[1] is not Symbol ? (form[1], "this is not a name") : (form[2], "this is not a list of parameters");
            throw BadForm("defmacro expects (defmacro name (parameter...) body...)", form, env, wrong, label);
        }
        // A module may make its own of some forms, for a program to ask for; see IsRedefined.
        var special = _forms.Find(name.Name);
        var redefines = special?.Redefinable == Redefinition.ByModuleMacro && env.ModuleName is not null;
        if (special is not null && !redefines)
            throw new EvalException($"defmacro: {name.Name} is a special form", name.Position);
        if (redefines) _specialFormsRedefined = true;

        RequireBindable(name);
        CheckPattern(parameters, new HashSet<string>(StringComparer.Ordinal));
        var body = form.Rest.Rest.Rest;
        var doc = TakeDoc(ref body);
        env.Define(name.Name,
            new MacroValue(name.Name, parameters, [..body], env) { DefinedAt = parameters.Position, Doc = doc });
        Interlocked.Increment(ref _macroGeneration);
        return name;
    }

    private static void CheckPattern(List pattern, HashSet<string> names)
    {
        var index = -1;
        var marked = false;
        foreach (var parameter in pattern)
        {
            index++;
            if (IsRestMarker(parameter))
            {
                if (marked || index != pattern.Count - 2) throw BadRestMarker(parameter.Position);
                marked = true;
            }
            else if (parameter is Symbol { Package: null, Name: ['&', ..] } unknown)
            {
                throw UnknownMarker(unknown);
            }
            else if (parameter is List nested)
            {
                CheckPattern(nested, names);
            }
            else if (parameter is not Symbol { Package: null } symbol)
            {
                throw new EvalException(
                    $"Parameters must be symbols or lists, got {parameter.ToSyntax()}", parameter.Position);
            }
            else if (!names.Add(symbol.Name))
            {
                throw DuplicateParameter($"Duplicate parameter: {symbol.Name}", symbol, pattern);
            }
            else
            {
                RequireBindable(symbol);
            }
        }
    }

    // (macroexpand-1 expr) expands expr once if it is a call of a macro, (macroexpand expr) until it is not, and
    // (macroexpand-all expr) also expands the calls inside it.
    private SExprBase EvalMacroexpand(List form, Environment env, string name)
    {
        if (form.Count != 2) throw Misshapen($"{name} takes exactly one argument", form);

        var code = Eval(form[1], env);
        return name switch
        {
            "macroexpand-1" => TryExpandOnce(code, env, out var once) ? once : code,
            "macroexpand" => ExpandWhole(code, env),
            _ => ExpandAll(code, env, ImmutableHashSet<string>.Empty, 0)
        };
    }

    private bool TryExpandOnce(SExprBase code, Environment env, out SExprBase expansion)
    {
        if (code is List { IsEmpty: false } call && call.First is Symbol { Package: null } head
            && (_forms.Find(head) is not { } special || IsRedefined(special, head, env))
            && (head.Home ?? env).TryLookup(head.Name, out var value) && value is MacroValue macro)
        {
            expansion = Expand(macro, call, env);
            return true;
        }

        expansion = code;
        return false;
    }

    private SExprBase ExpandWhole(SExprBase code, Environment env)
    {
        for (var count = 0; TryExpandOnce(code, env, out var expansion); code = expansion)
            if (++count > MaxExpansions)
                throw new EvalException("Macro expansion does not end", code.Position);
        return code;
    }

    // Quoted data is left as it is, as are the names that a form binds. A name bound around a call hides a macro of the
    // same name, so those are collected on the way in.
    private SExprBase ExpandAll(SExprBase code, Environment env, ImmutableHashSet<string> bound, int depth)
    {
        if (depth > MaxExpansions || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("Macro expansion does not end", code.Position);

        for (var count = 0; !IsHidden(code, bound) && TryExpandOnce(code, env, out var expansion); code = expansion)
            if (++count > MaxExpansions)
                throw new EvalException("Macro expansion does not end", code.Position);
        if (IsLiteral(code)) return MapLiteral(code, item => ExpandAll(item, env, bound, depth + 1));
        if (code is not List { IsEmpty: false } list) return code;

        SExprBase Inner(SExprBase item) => ExpandAll(item, env, bound, depth + 1);
        var items = list.ToArray();

        // Expands the items from the given one on, with the parameters bound.
        void Body(SExprBase[] forms, int from, SExprBase parameters)
        {
            var outer = bound;
            bound = bound.Union(NamesIn(parameters));
            for (var i = from; i < forms.Length; i++) forms[i] = Inner(forms[i]);
            bound = outer;
        }

        switch ((list.First as Symbol)?.Name)
        {
            case "quote" or "defrecord" or "defexception" or "defclass" or "definterface" or "reify" or "defgeneric" or "defprotocol": return code;
            case "quasiquote":
                return list.Count == 2 ? new List(items[0], ExpandUnquoted(items[1], env, bound, depth + 1)) : code;
            case "let" when list.Count >= 2 && items[1] is List bindings:
                var around = bound;
                var pairs = bindings.ToArray();
                for (var i = 1; i < pairs.Length; i += 2)
                {
                    // As when it runs, only a function sees the name it is being bound to, to call itself.
                    var isFunction = pairs[i] is List { IsEmpty: false, First: Symbol { Name: "lambda" or "async-lambda" } };
                    if (isFunction) bound = bound.Union(NamesIn(pairs[i - 1]));
                    pairs[i] = Inner(pairs[i]);
                    bound = bound.Union(NamesIn(pairs[i - 1]));
                }

                items[1] = new List(pairs);
                for (var i = 2; i < items.Length; i++) items[i] = Inner(items[i]);
                bound = around;
                break;
            case "using" when list.Count >= 2 && items[1] is List resources:
                var outside = bound;
                var named = resources.ToArray();
                for (var i = 1; i < named.Length; i += 2)
                {
                    named[i] = Inner(named[i]);
                    bound = bound.Union(NamesIn(named[i - 1]));
                }

                items[1] = new List(named);
                for (var i = 2; i < items.Length; i++) items[i] = Inner(items[i]);
                bound = outside;
                break;
            case "try":
                for (var i = 1; i < items.Length; i++)
                {
                    // A catch's pattern and name are not code.
                    if (items[i] is List { Count: >= 3, First: Symbol { Name: "catch" } } clause)
                    {
                        var parts = clause.ToArray();
                        Body(parts, 3, parts[2]);
                        items[i] = new List(parts);
                    }
                    else items[i] = Inner(items[i]);
                }

                break;
            case "lambda" or "async-lambda" or "define" when list.Count >= 2:
                Body(items, 2, items[1]);
                break;
            case "defmethod" or "defmacro" when list.Count >= 3:
                Body(items, 3, items[2]);
                break;
            case "extend" when list.Count >= 3:
                items[2] = Inner(items[2]);
                for (var i = 3; i < items.Length; i++)
                {
                    if (items[i] is not List { Count: >= 2 } clause) continue;
                    var method = clause.ToArray();
                    Body(method, 2, method[1]);
                    items[i] = new List(method);
                }

                break;
            default:
                for (var i = 0; i < items.Length; i++) items[i] = Inner(items[i]);
                break;
        }

        return new List(items);
    }

    // A name written in a template means what it did there, whatever is bound around it now.
    private static bool IsHidden(SExprBase code, ImmutableHashSet<string> bound) =>
        code is List { IsEmpty: false, First: Symbol { Home: null } head } && bound.Contains(head.Name);

    // The symbols in a parameter list or pattern.
    private static IEnumerable<string> NamesIn(SExprBase parameters) => parameters switch
    {
        Symbol symbol => [symbol.Name],
        List list => list.SelectMany(NamesIn),
        VectorValue vector => vector.Items.SelectMany(NamesIn),
        _ => []
    };

    // Inside a template only what is unquoted is code.
    private SExprBase ExpandUnquoted(SExprBase code, Environment env, ImmutableHashSet<string> bound, int depth)
    {
        if (IsLiteral(code)) return MapLiteral(code, item => ExpandUnquoted(item, env, bound, depth + 1));
        if (code is not List { IsEmpty: false } list) return code;
        if (list is { Count: 2, First: Symbol { Name: "unquote" or "unquote-splicing" } head })
            return new List(head, ExpandAll(list[1], env, bound, depth + 1));
        return new List([..list.Select(item => ExpandUnquoted(item, env, bound, depth + 1))]);
    }

    // The code to evaluate in place of a call of a macro.
    private SExprBase Expand(MacroValue macro, List call, Environment env)
    {
        macro.Deprecated.Value?.Invoke(call.Position);
        var generation = Volatile.Read(ref _macroGeneration);
        var forAsync = _expandForAsync;
        if (PerEvaluator<List, Expansion>.TryGet(call, this, out var known) && known.Macro == (object)macro
            && (known.Generation is null || known.Generation == generation && known.ForAsync == forAsync))
            return known.Code;

        var scope = new Environment(macro.Environment) { Frame = Frame.Call, Expanding = (macro, call) };
        try
        {
            Destructure(macro, macro.Parameters, call.Rest, scope, call.Position, nested: false, call);
        }
        catch (EvalException error)
        {
            throw WithNamesHint(error, macro, call, env);
        }

        var outer = (_expandingAt, _expandingIn, _expansionAsked, _expandForAsync, _expandingForAsync);
        // The macro's own code is not for EvalAsync, though what it asks awaits? about is.
        (_expandingAt, _expandingIn, _expansionAsked, _expandForAsync, _expandingForAsync) =
            (call.Position, env, false, false, forAsync);
        SExprBase code;
        bool asked;
        try
        {
            SExprBase result = NilValue.Instance;
            foreach (var expression in macro.Body) result = Eval(expression, scope);
            code = ToCode(result, macro, call.Position);
        }
        // What a macro raises on purpose is about the call of it, as what a function raises is about its argument.
        catch (EvalException e) when (e.Deliberate && call.Position.IsKnown)
        {
            throw e.RefusedBy(macro.Name, call.Position);
        }
        finally
        {
            asked = _expansionAsked;
            (_expandingAt, _expandingIn, _expansionAsked, _expandForAsync, _expandingForAsync) = outer;
        }

        PerEvaluator<List, Expansion>.Set(call, this, new Expansion(macro, code, asked ? generation : null, asked ? forAsync : null));
        return code;
    }

    private static void Destructure(
        MacroValue macro, List pattern, List arguments, Environment scope, SourcePosition at, bool nested, List? call = null,
        SourcePosition written = default)
    {
        var variadic = pattern.Count >= 2 && IsRestMarker(pattern[pattern.Count - 2]);
        var required = pattern.Count - (variadic ? 2 : 0);
        if (variadic ? arguments.Count < required : arguments.Count != required)
            // Within a parameter that takes a list apart, it is that pattern which was not matched.
        {
            if (!nested) throw WrongArity(macro, arguments.Count, at, call);
            var count = (variadic ? "at least " : "") + required;
            var shape = LoopShape(macro.Name);
            throw new EvalException(
                $"The macro {macro.Name} takes {count} argument(s) for {pattern.ToSyntax()} but was given {arguments.Count}", at)
            {
                Explain = _ => new Diagnostic("Wrong number of arguments")
                {
                    Primary = new Label(written.IsKnown && written != at ? written : default, shape is null
                        ? $"{macro.Name} takes {pattern.ToSyntax()} here, and this has {arguments.Count}"
                        : $"{macro.Name} needs a name and what it is over"),
                    Hint = shape is null ? $"Write it as {pattern.ToSyntax()}." : $"Write it as {shape}."
                }
            };
        }

        var parameters = pattern;
        for (var i = 0; i < required; i++, parameters = parameters.Rest, arguments = arguments.Rest)
            Bind(parameters.First, arguments.First);
        if (variadic) Bind(parameters.Rest.First, arguments);

        void Bind(SExprBase parameter, SExprBase argument)
        {
            if (parameter is Symbol symbol) scope.Define(symbol.Name, argument);
            else if (argument is List list)
                Destructure(macro, (List)parameter, list, scope, at, nested: true, written: list.Position);
            else
                throw new EvalException(
                    $"The macro {macro.Name} expects {parameter.ToSyntax()} here, but was given {argument.ToSyntax()}",
                    at)
                {
                    Explain = _ => new Diagnostic("Wrong part")
                    {
                        Primary = new Label(argument.Position == at ? default : argument.Position,
                            $"{macro.Name} takes a list here, as {parameter.ToSyntax()}"),
                        Hint = LoopShape(macro.Name) is { } shape
                            ? $"Write it as {shape}."
                            : $"Put it in a list, as {parameter.ToSyntax()}."
                    }
                };
        }
    }

    // What the loops of the core library look like, for one that has its first part wrong.
    private static string? LoopShape(string macro) => macro switch
    {
        "dotimes" => "(dotimes (i 10) (println i))",
        "dolist" => "(dolist (x items) (println x))",
        "doseq" => "(doseq (x items) (println x))",
        "doseq-chan" => "(doseq-chan (x in) (println x))",
        _ => null
    };

    // A macro may build its code from lazy sequences, which are made into the lists that code is made of.
    private static SExprBase ToCode(SExprBase value, MacroValue macro, SourcePosition at)
    {
        if (value is not (List or LazySeq or ConsSequence)) return value;

        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException($"The code made by the macro {macro.Name} is nested too deeply", at);

        var items = new List<SExprBase>();
        var changed = value is not List;
        for (var rest = (ISequence)value; rest.TryUncons(out var first, out var next); rest = next)
        {
            var item = ToCode(first, macro, at);
            changed |= !ReferenceEquals(item, first);
            items.Add(item);
        }

        if (!changed) return value;
        var list = List.Empty;
        for (var i = items.Count - 1; i > 0; i--) list = List.Cons(items[i], list);
        return items.Count == 0 ? List.Empty : List.Cons(items[0], list, value.Position);
    }
}
