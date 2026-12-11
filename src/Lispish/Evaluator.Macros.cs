using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// A macro: a function from the unevaluated arguments of a call to the code to evaluate in its place. Its parameters
/// may take apart a list argument, as <c>(x coll)</c> does.
/// </summary>
public sealed record MacroValue(string Name, List Parameters, ImmutableArray<SExprBase> Body, Environment Environment)
    : AtomBase
{
    public override string ToSyntax() => $"#<macro {Name}>";
}

public sealed partial class Evaluator
{
    // How many macros may be expanded in place of one another without a function being called.
    private const int MaxExpansions = 10_000;

    // What each call of a macro expanded to, so that a function's body is only expanded once. The macro is kept too:
    // redefining it makes a new value, and calls are then expanded again.
    private readonly ConditionalWeakTable<List, Expansion> _expansions = new();

    private sealed record Expansion(MacroValue Macro, SExprBase Code);

    // (defmacro name (parameter...) body...) binds a macro in the current scope.
    private Symbol EvalDefmacro(List form, Environment env)
    {
        if (form.Count < 4 || form[1] is not Symbol { Package: null } name || form[2] is not List parameters)
            throw new EvalException("defmacro expects (defmacro name (parameter...) body...)", form.Position);
        if (SpecialForms.Contains(name.Name))
            throw new EvalException($"defmacro: {name.Name} is a special form", name.Position);

        RequireBindable(name);
        CheckPattern(parameters, new HashSet<string>(StringComparer.Ordinal));
        env.Define(name.Name, new MacroValue(name.Name, parameters, [..form.Rest.Rest.Rest], env));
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
                throw new EvalException($"Duplicate parameter: {symbol.Name}", symbol.Position);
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
        if (form.Count != 2) throw new EvalException($"{name} takes exactly one argument", form.Position);

        var code = Eval(form[1], env);
        return name switch
        {
            "macroexpand-1" => TryExpandOnce(code, env, out var once) ? once : code,
            "macroexpand" => ExpandWhole(code, env),
            _ => ExpandAll(code, env, 0)
        };
    }

    private bool TryExpandOnce(SExprBase code, Environment env, out SExprBase expansion)
    {
        if (code is List { IsEmpty: false } call && call.First is Symbol { Package: null } head
            && !SpecialForms.Contains(head.Name)
            && (head.Home ?? env).TryLookup(head.Name, out var value) && value is MacroValue macro)
        {
            expansion = Expand(macro, call);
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

    // Quoted data is left as it is, as are the names that a form binds.
    private SExprBase ExpandAll(SExprBase code, Environment env, int depth)
    {
        if (depth > MaxExpansions || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("Macro expansion does not end", code.Position);

        code = ExpandWhole(code, env);
        if (code is not List { IsEmpty: false } list) return code;

        SExprBase Inner(SExprBase item) => ExpandAll(item, env, depth + 1);
        var items = list.ToArray();
        switch ((list.First as Symbol)?.Name)
        {
            case "quote": return code;
            case "quasiquote":
                return list.Count == 2 ? new List(items[0], ExpandUnquoted(items[1], env, depth + 1)) : code;
            case "let" when list.Count >= 2 && items[1] is List bindings:
                items[1] = new List([..bindings.Select((item, i) => i % 2 == 0 ? item : Inner(item))]);
                for (var i = 2; i < items.Length; i++) items[i] = Inner(items[i]);
                break;
            case "lambda" or "define" or "defmacro" or "defmethod" or "defgeneric" or "defrecord" or "defprotocol":
                // What follows the head is a name or parameters, and for a method or macro, so is what comes next.
                var from = (list.First as Symbol)!.Name is "defmethod" or "defmacro" ? 3 : 2;
                for (var i = from; i < items.Length; i++) items[i] = Inner(items[i]);
                break;
            default:
                for (var i = 0; i < items.Length; i++) items[i] = Inner(items[i]);
                break;
        }

        return new List(items);
    }

    // Inside a template only what is unquoted is code.
    private SExprBase ExpandUnquoted(SExprBase code, Environment env, int depth)
    {
        if (code is not List { IsEmpty: false } list) return code;
        if (list is { Count: 2, First: Symbol { Name: "unquote" or "unquote-splicing" } head })
            return new List(head, ExpandAll(list[1], env, depth + 1));
        return new List([..list.Select(item => ExpandUnquoted(item, env, depth + 1))]);
    }

    // The code to evaluate in place of a call of a macro.
    private SExprBase Expand(MacroValue macro, List call)
    {
        if (_expansions.TryGetValue(call, out var known) && known.Macro == (object)macro) return known.Code;

        var scope = new Environment(macro.Environment) { Frame = Frame.Call };
        Destructure(macro, macro.Parameters, call.Rest, scope, call.Position, nested: false);

        var outer = _expandingAt;
        _expandingAt = call.Position;
        SExprBase code;
        try
        {
            SExprBase result = NilValue.Instance;
            foreach (var expression in macro.Body) result = Eval(expression, scope);
            code = ToCode(result);
        }
        finally
        {
            _expandingAt = outer;
        }

        _expansions.AddOrUpdate(call, new Expansion(macro, code));
        return code;
    }

    private static void Destructure(
        MacroValue macro, List pattern, List arguments, Environment scope, SourcePosition at, bool nested)
    {
        var variadic = pattern.Count >= 2 && IsRestMarker(pattern[pattern.Count - 2]);
        var required = pattern.Count - (variadic ? 2 : 0);
        if (variadic ? arguments.Count < required : arguments.Count != required)
            throw new EvalException(
                $"The macro {macro.Name} takes {(variadic ? "at least " : "")}{required} argument(s)"
                + (nested ? $" for {pattern.ToSyntax()}" : "") + $" but was given {arguments.Count}", at);

        var parameters = pattern;
        for (var i = 0; i < required; i++, parameters = parameters.Rest, arguments = arguments.Rest)
            Bind(parameters.First, arguments.First);
        if (variadic) Bind(parameters.Rest.First, arguments);

        void Bind(SExprBase parameter, SExprBase argument)
        {
            if (parameter is Symbol symbol) scope.Define(symbol.Name, argument);
            else if (argument is List list) Destructure(macro, (List)parameter, list, scope, at, nested: true);
            else
                throw new EvalException(
                    $"The macro {macro.Name} expects {parameter.ToSyntax()} here, but was given {argument.ToSyntax()}",
                    at);
        }
    }

    // A macro may build its code from lazy sequences, which are made into the lists that code is made of.
    private static SExprBase ToCode(SExprBase value)
    {
        if (value is not (List or LazySeq or ConsSequence)) return value;

        var items = new List<SExprBase>();
        var changed = value is not List;
        for (var rest = (ISequence)value; rest.TryUncons(out var first, out var next); rest = next)
        {
            var item = ToCode(first);
            changed |= !ReferenceEquals(item, first);
            items.Add(item);
        }

        if (!changed) return value;
        var list = List.Empty;
        for (var i = items.Count - 1; i > 0; i--) list = List.Cons(items[i], list);
        return items.Count == 0 ? List.Empty : List.Cons(items[0], list, value.Position);
    }
}
