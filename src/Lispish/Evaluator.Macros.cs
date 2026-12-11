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

    // The code to evaluate in place of a call of a macro.
    private SExprBase Expand(MacroValue macro, List call)
    {
        if (_expansions.TryGetValue(call, out var known) && known.Macro == (object)macro) return known.Code;

        var scope = new Environment(macro.Environment) { IsCall = true };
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
