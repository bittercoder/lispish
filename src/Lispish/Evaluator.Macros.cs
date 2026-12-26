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
    internal override string KindName => "Macro";

    // Told where it is expanded, once it has been deprecated.
    internal Aside<Action<SourcePosition>?> Deprecated { get; init; }

    /// <summary>The leading string of its body, which says what it does; null if it has none.</summary>
    public string? Doc { get; init; }

    /// <summary>How a call of it is written, where it declares that; null if not.</summary>
    internal Evaluator.SpecialForm? Shape => Declared?.Value;

    /// <summary>The same, which for the library's macros is read when it is first asked for.</summary>
    internal Lazy<Evaluator.SpecialForm>? Declared { get; init; }

    /// <summary>Whether the shape refuses no call that the parameters take.</summary>
    internal bool ShapeOnlyCounts { get; init; }

    /// <summary>Where its parameters were written.</summary>
    internal SourcePosition DefinedAt { get; init; }

    public override string ToSyntax() => $"#<macro {Name}>";
}

public sealed partial class Evaluator
{
    // What a macro asked of the code around it may be answered differently once there is another.
    internal void MacrosChanged() => Interlocked.Increment(ref _macroGeneration);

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

    // Whether code is being expanded only to see what is in it, which is not the time to report what is wrong with it.
    [ThreadStatic] private static bool _expandingToLook;

    internal bool TryExpandOnce(SExprBase code, Environment env, out SExprBase expansion)
    {
        if (code is List { IsEmpty: false } call && call.First is Symbol { Package: null } head
            && Meaning(head, env) is null
            && (head.Home ?? env).TryLookup(head.Name, out var value) && value is MacroValue macro)
        {
            expansion = Expand(macro, call, env);
            return true;
        }

        expansion = code;
        return false;
    }

    internal SExprBase ExpandWhole(SExprBase code, Environment env)
    {
        for (var count = 0; TryExpandOnce(code, env, out var expansion); code = expansion)
            if (++count > MaxExpansions)
                throw new EvalException("Macro expansion does not end", code.Position);
        return code;
    }

    // How deep in the code a call that cannot be expanded may be, for the rest of the code still to be looked at.
    private const int MaxDepthToKeep = 200;

    // What a form's descriptor says is not code is left as it is, such as quoted data and the names that it binds. A
    // name bound around a call hides a macro of the same name, so those are collected on the way in.
    internal SExprBase ExpandAll(SExprBase code, Environment env, ImmutableHashSet<string> bound, int depth)
    {
        if (depth > MaxExpansions || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("Macro expansion does not end", code.Position);

        for (var count = 0; !IsHidden(code, bound); )
        {
            // Read here, as a filter runs before the finally blocks inside the try have put the flag back.
            var looking = _expandingToLook;
            SExprBase expansion;
            try
            {
                if (!TryExpandOnce(code, env, out expansion)) break;
            }
            // Only the call that cannot be expanded is left as it is: an await around it, or beside it, has still to be
            // seen, or the code would be run as if it had none, and the await blamed instead of the mistake.
            // Far down, what failed is a macro that expands without end, and what has been made of it is too deep to keep.
            catch (EvalException) when (looking && depth < MaxDepthToKeep && RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                return code;
            }

            if (++count > MaxExpansions)
                throw new EvalException("Macro expansion does not end", code.Position);
            code = expansion;
        }

        if (IsLiteral(code)) return MapLiteral(code, item => ExpandAll(item, env, bound, depth + 1));
        if (code is not List { IsEmpty: false } list) return code;

        var items = list.ToArray();
        if (Meaning(list.First, env, bound) is { } form)
            ExpandParts(items, 1, PartMatcher.ForForm(form.PartsOf(list)), env, ref bound, bound, depth);
        else
            for (var i = 0; i < items.Length; i++) items[i] = ExpandAll(items[i], env, bound, depth + 1);
        return Rewritten(list, items);
    }

    // The list of the items, which is the one they came from if none of them is another.
    private static List Rewritten(List original, SExprBase[] items)
    {
        var i = 0;
        foreach (var item in original)
            if (!ReferenceEquals(item, items[i++]))
                return Rebuild(items, original.Position);
        return original;
    }

    // Expands the items from the given one on, each as the part it is. What a part binds is bound for those after it.
    private void ExpandParts(SExprBase[] items, int from, PartMatcher matcher, Environment env,
        ref ImmutableHashSet<string> bound, ImmutableHashSet<string> outer, int depth)
    {
        // outer is what is bound where the form is written, which a value evaluated before the form is run sees.
        SExprBase? waiting = null; // a name whose value does not see it
        for (var i = from; i < items.Length; i++)
        {
            var part = matcher.Next(items[i]);
            if (part.BoundAfterNext)
            {
                waiting = items[i];
                continue;
            }

            // As when it runs, only a function sees the name it is being bound to, to call itself.
            if (waiting is not null && MakesFunction(items[i], env, bound)) bound = bound.Union(NamesIn(waiting));
            if (part is { Role: PartRole.Value, ByForm: false, Parts: null })
                items[i] = ExpandAll(items[i], env, outer, depth + 1);
            else
                items[i] = ExpandPart(items[i], part, env, ref bound, outer, depth);
            if (waiting is null) continue;
            bound = bound.Union(NamesIn(waiting));
            waiting = null;
        }
    }

    private SExprBase ExpandPart(SExprBase item, FormPart part, Environment env, ref ImmutableHashSet<string> bound,
        ImmutableHashSet<string> outer, int depth)
    {
        if (part.Parts is not null && item is List { IsEmpty: false } group)
        {
            var members = group.ToArray();
            var inside = bound;
            var (matcher, from) = PartMatcher.ForGroup(part);
            ExpandParts(members, from, matcher, env, ref inside, outer, depth + 1);
            // What a group binds stays in it, as with a catch clause, unless it is for what follows.
            if (part.PassesOnBinds) bound = inside;
            if (part.Role == PartRole.Binds) bound = bound.Union(NamesIn(item));
            return Rewritten(group, members);
        }

        if (part.Special == PartSpecial.NameOrValue && item is not List) return item;
        if (part.Special == PartSpecial.Template) return ExpandUnquoted(item, env, bound, depth + 1);
        switch (part.Role)
        {
            case PartRole.Data:
                return item;
            case PartRole.Binds:
                bound = bound.Union(NamesIn(item));
                return item;
            default:
                return ExpandAll(item, env, bound, depth + 1);
        }
    }

    private bool MakesFunction(SExprBase code, Environment env, ImmutableHashSet<string>? bound) =>
        code is List { IsEmpty: false } list && Meaning(list.First, env, bound) is { MakesFunction: true };

    private static bool IsHidden(SExprBase code, ImmutableHashSet<string> bound) =>
        code is List { IsEmpty: false, First: Symbol head } && IsHiddenBy(head, bound);

    // The symbols in a parameter list or pattern.
    internal static IEnumerable<string> NamesIn(SExprBase parameters) => parameters switch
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
        var items = list.ToArray();
        if (list.Count == 2 && (Is(list.First, "unquote") || Is(list.First, "unquote-splicing")))
            items[1] = ExpandAll(items[1], env, bound, depth + 1);
        else
            for (var i = 0; i < items.Length; i++) items[i] = ExpandUnquoted(items[i], env, bound, depth + 1);
        return Rewritten(list, items);
    }

    // The code to evaluate in place of a call of a macro.
    private SExprBase Expand(MacroValue macro, List call, Environment env)
    {
        macro.Deprecated.Value?.Invoke(call.Position);
        var generation = Generation;
        var forAsync = _expandForAsync;
        if (PerEvaluator<List, Expansion>.TryGet(call, this, out var known) && known.Macro == (object)macro
            && (known.Generation is null || known.Generation == generation && known.ForAsync == forAsync))
            return known.Code;

        // Once for each call that is expanded, so it costs nothing where the expansion is what is run. A shape that
        // only counts the arguments is asked only where the parameters do not take them, to say so in its words.
        if (!macro.ShapeOnlyCounts && macro.Shape is { } shape) MacroShape.Check(shape, call, env);

        var scope = new Environment(macro.Environment) { Frame = Frame.Call, Expanding = (macro, call) };
        try
        {
            Destructure(macro, macro.Parameters, call.Rest, scope, call.Position, nested: false, call);
        }
        catch (EvalException error)
        {
            if (macro.ShapeOnlyCounts) MacroShape.Check(macro.Shape!, call, env);
            throw WithNamesHint(error, macro, call, env);
        }

        var outer = (ExpandingAt, _expandingIn, _expansionAsked, _expandForAsync, _expandingForAsync, _expandingToLook);
        // The macro's own code is not for EvalAsync, though what it asks awaits? about is.
        (ExpandingAt, _expandingIn, _expansionAsked, _expandForAsync, _expandingForAsync, _expandingToLook) =
            (call.Position, env, false, false, forAsync, false);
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
            (ExpandingAt, _expandingIn, _expansionAsked, _expandForAsync, _expandingForAsync, _expandingToLook) = outer;
        }

        PerEvaluator<List, Expansion>.Set(call, this, new Expansion(macro, code, asked ? generation : null, asked ? forAsync : null));
        return code;
    }

    private static void Destructure(
        MacroValue macro, List pattern, List arguments, Environment scope, SourcePosition at, bool nested, List? call = null,
        SourcePosition written = default)
    {
        var (required, variadic) = PatternArity(pattern);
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

    // What the loop of a library looks like that declares no shape, for one that has its first part wrong.
    private static string? LoopShape(string macro) => macro == "dolist" ? "(dolist (x items) (println x))" : null;

    // How many arguments a macro's pattern, or one inside it, takes at least, and whether it takes more.
    internal static (int Required, bool Variadic) PatternArity(List pattern)
    {
        var variadic = pattern.Count >= 2 && IsRestMarker(pattern[pattern.Count - 2]);
        return (pattern.Count - (variadic ? 2 : 0), variadic);
    }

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
