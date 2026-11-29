namespace Lispish;

// Functions on lists and lazy sequences. Wherever one is expected, nil is accepted and treated as the empty list.
public sealed partial class Evaluator
{
    private void DefineListFunctions()
    {
        DefineBuiltin("cons", args => args.Count == 2
            ? Cons(args[0], AsSequence(args[1], "cons"))
            : throw new EvalException("cons takes exactly two arguments", default));

        DefineBuiltin("list", args => new List(args.ToArray()));
        DefineSequenceAccessor("empty?", sequence => Boolean(!sequence.TryUncons(out _, out _)));
        DefineSequenceAccessor("first", sequence =>
            sequence.TryUncons(out var first, out _) ? first : NilValue.Instance);
        DefineSequenceAccessor("rest", sequence =>
            sequence.TryUncons(out _, out var rest) ? (SExprBase)rest : List.Empty);

        // The traditional names are the very same functions.
        Alias("car", "first");
        Alias("cdr", "rest");
    }

    // Putting an item in front never looks inside the sequence, so it doesn't force a lazy one.
    private static SExprBase Cons(SExprBase first, ISequence rest) =>
        rest is List list ? List.Cons(first, list) : new ConsSequence(first, rest);

    // (lazy-seq body...) evaluates the body when the sequence is first read, not now.
    private SExprBase EvalLazySeq(List form, Environment env)
    {
        if (form.Count < 2) throw new EvalException("lazy-seq expects (lazy-seq body...)", form.Position);

        var body = form.Rest;
        return Defer(() =>
        {
            var scope = new Environment(env);
            SExprBase result = NilValue.Instance;
            foreach (var expression in body) result = Eval(expression, scope);
            return result as ISequence ?? (result is NilValue
                ? List.Empty
                : throw new EvalException(
                    $"lazy-seq: expected a list or sequence, got {result.ToSyntax()}", form.Position));
        }, form.Position);
    }

    // A lazy sequence whose producer counts towards the call depth, as producing one may require producing others.
    private LazySeq Defer(Func<ISequence> produce, SourcePosition at) => new(() =>
    {
        if (_depth >= MaxCallDepth) throw new EvalException($"Call depth exceeded {MaxCallDepth}", at);
        _depth++;
        try
        {
            return produce();
        }
        finally
        {
            _depth--;
        }
    }, at);

    private void DefineSequenceAccessor(string name, Func<ISequence, SExprBase> body) =>
        DefineBuiltin(name, args => args.Count == 1
            ? body(AsSequence(args[0], name))
            : throw new EvalException($"{name} takes exactly one argument", default));

    private void Alias(string alias, string name)
    {
        _global.TryLookup(name, out var value);
        _global.Define(alias, value);
    }

    private static ISequence AsSequence(SExprBase value, string name) => value switch
    {
        ISequence sequence => sequence,
        NilValue => List.Empty,
        _ => throw new EvalException($"{name}: expected a list, got {value.ToSyntax()}", default)
    };
}
