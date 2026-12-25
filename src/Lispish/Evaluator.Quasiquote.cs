using System.Collections.Immutable;
using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> QuotingForms => new()
    {
        ["quote"] = new("(quote x)", "Gives x as it is written, without evaluating it. 'x is short for it.") { Evaluate = static (_, form) => Step.Value(EvalQuote(form)), Parts = [FormPart.Data("form") with { Special = PartSpecial.Quoted }] },
        ["quasiquote"] = new("(quasiquote template)", "Like quote, but evaluates what is marked by unquote (,x) and splices what is marked by unquote-splicing (,@x). `template is short for it.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalQuasiquote(form, context.KernelScope)), Parts = [P.Template("template")] },
        ["unquote"] = new("(unquote x)", "Marks x, inside a quasiquote, to be evaluated and put in its place. ,x is short for it. It is an error outside a quasiquote.") { Evaluate = static (_, form) => throw UnquoteOutside(form), Parts = [FormPart.Code("form")] },
        ["unquote-splicing"] = new("(unquote-splicing list)", "Marks a list, inside a quasiquote, to have its items put in its place. ,@x is short for it. It is an error outside a quasiquote.") { Evaluate = static (_, form) => throw SpliceOutside(form), Parts = [FormPart.Code("list")], Arity = Arity.Unchecked }
    };

    private int _gensyms;
    [ThreadStatic] private static SourcePosition? _expandingAt; // where the macro call being expanded is

    private void DefineGensym() => DefineBuiltin("gensym", args => args switch
    {
        [] => Gensym("G"),
        [StringValue prefix] => Gensym(prefix.Value),
        _ => throw EvalException.Misused("gensym expects (gensym) or (gensym \"prefix\")")
    }, signature: "& prefix", doc: "Makes a symbol that no one has written, as far as can be arranged. Its name starts with the prefix, or G.");

    // (symbol "name") is the symbol with that name, which means what that name means where it is used. It is how a macro
    // makes a name from parts, such as point-x from point and x.
    private void DefineSymbol() => DefineBuiltin("symbol", args => args switch
    {
        [StringValue { Value.Length: 0 }] => throw new EvalException("symbol: a name cannot be empty", default),
        [StringValue name] when name.Value.Any(c => char.IsWhiteSpace(c) || "()[]{}\"'`,;".Contains(c)) =>
            throw new EvalException(
                $"symbol: a name cannot hold spaces, brackets, quotes or semicolons, got {name.ToSyntax()}", default),
        [StringValue name] => new Symbol(name.Value),
        [var other] => throw new EvalException($"symbol: expected a string, got {other.ToSyntax()}", default),
        _ => throw EvalException.Misused("symbol expects (symbol \"name\")")
    }, signature: "name", doc: "Gives the symbol with the name, which is a string. A macro uses it to make a name from parts.");

    // A name that no one has written, as far as can be arranged.
    private Symbol Gensym(string prefix) => new($"{prefix}__{Interlocked.Increment(ref _gensyms)}");

    private static SExprBase EvalQuote(List list) => list.Count == 2
        ? list[1]
        : throw Misshapen("quote takes exactly one argument", list);

    private static EvalException UnquoteOutside(List form) =>
        new("unquote (,) can only be used inside a quasiquote (`)", form.Position);

    // It is run where no template takes it: with none around it, or in the code of a , or ,@ within one.
    private static EvalException SpliceOutside(List form) =>
        new("unquote-splicing (,@) can only be used inside a quasiquote (`)", form.Position)
        {
            Details = new Diagnostic("Nothing to splice into")
            {
                Primary = new Label(default, "this is in code that is run, not in a ` template"),
                Text = "unquote-splicing (,@) can only be used inside a quasiquote (`).",
                Hint = "Write ` before the list that it splices into, as in `(1 ,@parts)."
            }
        };

    // `x is x as written, except that ,y is replaced by the value of y, ,@y has the items of y spliced in, and each
    // name ending in # is replaced by a fresh one.
    private SExprBase EvalQuasiquote(List form, Environment env)
    {
        if (form.Count != 2) throw Misshapen("quasiquote takes exactly one argument", form);
        return new Template(this, env).Fill(form[1], depth: 1);
    }

    // A template's names keep their meaning, so binding one would not do what it appears to.
    internal static void RequireBindable(Symbol name)
    {
        if (name.Home is not null)
            throw new EvalException(
                $"Cannot bind {name.Name}, which is written in a template: "
                + $"use {name.Name}# for a fresh name, or ,'{name.Name} to mean it", name.Position);
    }

    private sealed class Template(Evaluator evaluator, Environment env)
    {
        private Dictionary<string, Symbol>? _fresh;
        private readonly Environment _home = env.DefinitionScope();

        // The depth counts the quasiquotes around an expression, less the unquotes: only at 1 is an unquote ours.
        public SExprBase Fill(SExprBase expr, int depth) => expr switch
        {
            Symbol { Package: null } symbol when symbol.Name.Length > 1 && symbol.Name[^1] == '#' => Fresh(symbol),
            Symbol { Home: null } symbol when symbol.Name != "&" =>
                symbol.WithHome(_home) with { Position = _expandingAt ?? symbol.Position },
            List { IsEmpty: false } list => FillList(list, depth),
            VectorValue vector => new VectorValue([.. FillItems(vector.Items, depth)]) { Position = _expandingAt ?? vector.Position },
            SetValue set => FillSet(set, depth),
            MapValue map => FillMap(map, depth),
            // A literal in the template belongs to the call too, as errors are often reported where a value was written.
            AtomBase atom when _expandingAt is { } at => atom with { Position = at },
            _ => expr
        };

        private Symbol Fresh(Symbol symbol)
        {
            _fresh ??= new(StringComparer.Ordinal);
            if (!_fresh.TryGetValue(symbol.Name, out var fresh))
                _fresh[symbol.Name] = fresh = evaluator.Gensym(symbol.Name[..^1]);
            return fresh;
        }

        private SExprBase FillList(List list, int depth)
        {
            if (Marker(list) is { } marker)
            {
                var inner = marker == "quasiquote" ? depth + 1 : depth - 1;
                if (inner == 0)
                    return marker == "unquote"
                        ? evaluator.Eval(list[1], env)
                        : throw new EvalException("unquote-splicing (,@) needs a list to splice into", list.Position);
                return Build([list.First, Fill(list[1], inner)], At(list));
            }

            var items = new List<SExprBase>(list.Count);
            foreach (var item in list)
            {
                if (depth == 1 && item is List { IsEmpty: false } splice && Marker(splice) == "unquote-splicing")
                    Splice(splice, items);
                else
                    items.Add(Fill(item, depth));
            }

            var built = Build(items, At(list));
            if (depth != 1 || ResolvePath(built, list.Position, env) is var resolved && ReferenceEquals(resolved, built))
                return built;
            return List.Cons(resolved.First, resolved.Rest, At(list));
        }

        // The items of a vector or set in a template, with any ,@ spliced in.
        private List<SExprBase> FillItems(IEnumerable<SExprBase> source, int depth)
        {
            var items = new List<SExprBase>();
            foreach (var item in source)
            {
                if (depth == 1 && item is List { IsEmpty: false } splice && Marker(splice) == "unquote-splicing")
                    Splice(splice, items);
                else
                    items.Add(Fill(item, depth));
            }

            return items;
        }

        private SExprBase FillSet(SetValue set, int depth)
        {
            var items = FillItems(set.Items, depth);
            var filled = ImmutableHashSet.CreateBuilder<SExprBase>();
            foreach (var item in items)
                if (!filled.Add(item)) throw Duplicate("set", item, item);
            return new SetValue(filled.ToImmutable()) { Position = _expandingAt ?? set.Position };
        }

        private SExprBase FillMap(MapValue map, int depth)
        {
            var filled = ImmutableDictionary.CreateBuilder<SExprBase, SExprBase>();
            foreach (var (key, value) in map.Items)
            {
                var name = Fill(key, depth);
                if (!filled.TryAdd(name, Fill(value, depth))) throw Duplicate("map", name, name);
            }

            return new MapValue(filled.ToImmutable()) { Position = _expandingAt ?? map.Position };
        }

        private void Splice(List splice, List<SExprBase> items)
        {
            var value = evaluator.Eval(splice[1], env);
            if (value is NilValue) return;
            if (!Sequences.IsSequence(value))
                throw new EvalException(
                    $"unquote-splicing (,@): expected a list or sequence, got {value.ToSyntax()}", splice.Position)
                {
                    Explain = _ => new Diagnostic("Nothing to splice")
                    {
                        Primary = new Label(default, $"this is {Blame.Describe(value)}, not a list"),
                        Hint = "To put in one value, write , rather than ,@."
                    }
                };
            for (var rest = (ISequence)value; rest.TryUncons(out var first, out var next); rest = next)
                items.Add(first);
        }

        private SourcePosition At(List list) => _expandingAt ?? list.Position;

        private static string? Marker(List list) =>
            list is { Count: 2, First: Symbol { Package: null, Name: "quasiquote" or "unquote" or "unquote-splicing" } head }
                ? head.Name
                : null;

        private static List Build(IReadOnlyList<SExprBase> items, SourcePosition at)
        {
            if (items.Count == 0) return List.Empty;
            var rest = List.Empty;
            for (var i = items.Count - 1; i > 0; i--) rest = List.Cons(items[i], rest);
            return List.Cons(items[0], rest, at);
        }
    }
}
