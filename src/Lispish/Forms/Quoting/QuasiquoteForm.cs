using System.Collections.Immutable;
using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// `x is x as written, except that ,y is replaced by the value of y, ,@y has the items of y spliced in, and each name
/// ending in # is replaced by a fresh one.
/// </summary>
internal sealed class QuasiquoteForm() : KernelForm("quasiquote")
{
    protected override Evaluator.SpecialForm Describe() => new("(quasiquote template)", "Like quote, but evaluates what is marked by unquote (,x) and splices what is marked by unquote-splicing (,@x). `template is short for it.")
    {
        Check = FormErrors.OneArgument("quasiquote"),
        Parts = [P.Template("template")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(new Template(evaluator, env).Fill(form[1], depth: 1));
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
                symbol.WithHome(_home) with { Position = Placed(symbol.Position) },
            List { IsEmpty: false } list => FillList(list, depth),
            // () as the template has it is written where the call is, as a list with items is.
            List { Position.HasLocation: true } empty when Evaluator.ExpandingAt is not null =>
                empty with { Position = Placed(empty.Position) },
            VectorValue vector => FillVector(vector, depth),
            SetValue set => FillSet(set, depth),
            MapValue map => FillMap(map, depth),
            // A literal in the template belongs to the call too, as errors are often reported where a value was written.
            AtomBase atom when Evaluator.ExpandingAt is not null => atom with { Position = Placed(atom.Position) },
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
                return Build([list.First, Fill(list[1], inner)], Placed(list.Position));
            }

            var items = new List<SExprBase>(list.Count);
            foreach (var item in list)
            {
                if (depth == 1 && item is List { IsEmpty: false } splice && Marker(splice) == "unquote-splicing")
                    Splice(splice, items);
                else
                    items.Add(Fill(item, depth));
            }

            var built = Build(items, Placed(list.Position));
            // A list that ,@ left empty is still one that the template wrote.
            if (built.IsEmpty && Evaluator.ExpandingAt is not null)
                return new List { Position = Placed(list.Position) };
            // Whether what follows the head is the template's own, and not what it unquotes.
            var literal = list.Count > 1 && (list[1] is not List { IsEmpty: false } part || Marker(part) is null);
            if (depth != 1 || evaluator.ResolvePath(built, list.Position, literal, env) is var resolved && ReferenceEquals(resolved, built))
                return built;
            return List.Cons(resolved.First, resolved.Rest, Placed(list.Position));
        }

        // An empty one has no position, as an empty list has none: the debugger takes a function whose parameters have
        // none to be one that a macro made.
        private VectorValue FillVector(VectorValue vector, int depth)
        {
            var items = FillItems(vector.Items, depth);
            return new VectorValue([.. items]) { Position = items.Count == 0 ? default : Placed(vector.Position) };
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
                if (!filled.Add(item)) throw Evaluator.Duplicate("set", item, item);
            return new SetValue(filled.ToImmutable()) { Position = Placed(set.Position) };
        }

        private SExprBase FillMap(MapValue map, int depth)
        {
            var filled = ImmutableDictionary.CreateBuilder<SExprBase, SExprBase>();
            foreach (var (key, value) in map.Items)
            {
                var name = Fill(key, depth);
                if (!filled.TryAdd(name, Fill(value, depth))) throw Evaluator.Duplicate("map", name, name);
            }

            return new MapValue(filled.ToImmutable()) { Position = Placed(map.Position) };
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

        // A template's code is where the macro is called, and keeps the dialect of the template.
        private static SourcePosition Placed(SourcePosition written) =>
            Evaluator.ExpandingAt?.ForCodeWrittenAt(written) ?? written;

        private static string? Marker(List list) =>
            list is { Count: 2, First: Symbol { Package: null } head }
            && Evaluator.Unprefixed(head.Name) is var name and ("quasiquote" or "unquote" or "unquote-splicing")
                ? name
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
