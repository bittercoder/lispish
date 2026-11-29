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

        DefineSequenceFunction("take", WholeNumber, Take);
        DefineSequenceFunction("drop", WholeNumber, Drop);
        DefineSequenceFunction("map", Function, Map);
        DefineSequenceFunction("filter", Function, Filter);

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

    // A function of (something, sequence) that gives a lazy sequence. It needs its call position, for errors raised
    // when the result is later read.
    private void DefineSequenceFunction<T>(
        string name, Func<SExprBase, string, T> read, Func<T, ISequence, SourcePosition, LazySeq> body) =>
        _global.Define(name, new BuiltinFunction(name, (args, at) =>
        {
            if (args.Count != 2) throw new EvalException($"{name} takes exactly two arguments", default);
            var leading = read(args[0], name); // checked first, so errors are reported in argument order
            return body(leading, AsSequence(args[1], name), at);
        }));

    private LazySeq Take(long count, ISequence source, SourcePosition at) => Defer(
        () => count > 0 && source.TryUncons(out var first, out var rest)
            ? new ConsSequence(first, Take(count - 1, rest, at))
            : List.Empty,
        at);

    // The producer advances the variables it captured, so items passed over can be collected.
    private LazySeq Drop(long count, ISequence source, SourcePosition at) => Defer(() =>
    {
        while (count > 0 && source.TryUncons(out _, out var rest))
        {
            source = rest;
            count--;
        }

        return source;
    }, at);

    private LazySeq Map(SExprBase function, ISequence source, SourcePosition at) => Defer(
        () => source.TryUncons(out var first, out var rest)
            ? new ConsSequence(Invoke(function, [first], at), Map(function, rest, at))
            : List.Empty,
        at);

    private LazySeq Filter(SExprBase predicate, ISequence source, SourcePosition at) => Defer(() =>
    {
        while (source.TryUncons(out var first, out var rest))
        {
            if (IsTruthy(Invoke(predicate, [first], at))) return new ConsSequence(first, Filter(predicate, rest, at));
            source = rest;
        }

        return List.Empty;
    }, at);

    // Calls a Lispish function from C#.
    private SExprBase Invoke(SExprBase function, SExprBase[] args, SourcePosition at)
    {
        if (function is GenericFunction generic) function = generic.Dispatch(args, at);
        if (function is BuiltinFunction builtin) return CallBuiltin(builtin, args, at);

        var closure = (ClosureValue)function;
        var scope = Bind(closure, args, at);
        SExprBase result = NilValue.Instance;
        foreach (var expression in closure.Body) result = Eval(expression, scope);
        return result;
    }

    private static SExprBase Function(SExprBase value, string name) => IsFunction(value)
        ? value
        : throw new EvalException($"{name}: expected a function, got {value.ToSyntax()}", default);

    // Counts beyond long's range are as good as endless.
    private static long WholeNumber(SExprBase value, string name) => value switch
    {
        ByteValue b => b.Value,
        IntValue i => i.Value,
        BigIntValue b => b.Value.Sign < 0 ? 0 : long.MaxValue,
        _ => throw new EvalException($"{name}: expected a whole number, got {value.ToSyntax()}", default)
    };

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
