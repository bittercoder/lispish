namespace Lispish;

// Functions on sequences: lists, lazy sequences and record sequences. Wherever one is expected, nil is accepted and
// treated as the empty list.
public sealed partial class Evaluator
{
    private BuiltinFunction _apply = null!;

    private void DefineListFunctions()
    {
        // The body is for when a built-in calls apply; an ordinary call is spread by Eval, so that it can be a tail call.
        _apply = new BuiltinFunction("apply", (args, at) =>
        {
            var (function, spread) = Spread(args);
            return Invoke(function, spread, at);
        })
        {
            Signature = new CallSignature("apply", ["f", "& args"]),
            Doc = "Calls f with the arguments given, and the items of the last argument, which is a list."
        };
        _core.Define("apply", _apply);

        DefineBuiltin("cons", args => args.Count == 2
            ? Cons(args[0], AsSequence(args[1], "cons", 1))
            : throw EvalException.Misused("cons takes exactly two arguments"),
            signature: ["x", "coll"], doc: "Gives a sequence of x followed by the items of coll. A lazy coll is not forced.");

        // A value as it would be written, which Lispish has no other way to find out.
        DefineArgumentChecks();
        DefineBuiltin("%collection-text", args =>
            args[0] is DotNetObject dotnet && dotnet.CollectionText() is { } text ? new StringValue(text) : NilValue.Instance);
        DefineBuiltin("pr-str", args => new StringValue(string.Join(' ', args.Select(value => value.ToSyntax()))),
            signature: ["& values"], doc: "Gives the values as a string, each written as it would be read, with a space between.");

        DefineBuiltin("list", args => new List(args.ToArray()), signature: ["& items"], doc: "Makes a list of the arguments.");
        DefineBuiltin("list?", args => args.Count == 1
            ? Boolean(args[0] is List)
            : throw EvalException.Misused("list? takes exactly one argument"),
            signature: ["x"], doc: "True if x is a list. A lazy sequence is not one.");
        DefineSequenceProtocol();

        DefineBuiltin("%size", args => Size(args[0]) is { } size ? Numbers.Int(size) : NilValue.Instance);

        DefineBuiltin("%answer", args => Boolean(Answer(args[1], ((StringValue)args[0]).Value, default)));
        DefineBuiltin("%seqable?", args => Boolean(IsSeqable(args[0])));
        DefineBuiltin("%string?", args => Boolean(args[0] is StringValue));
        DefineSequenceFunction("take", WholeNumber, Take, ["n", "coll"], "Gives a lazy sequence of the first n items of coll, or all of them if there are fewer.");
        DefineSequenceFunction("drop", WholeNumber, Drop, ["n", "coll"], "Gives a lazy sequence of coll without its first n items.");
        DefineMap();
        DefinePairs();
        DefineVectors();
        DefineMapsAndSets();
        DefineFrames();
        DefineFrameFiles();
        DefineAtoms();
        DefineAgents();
        DefineTransactions();
        DefineTypeNames();
        DefineSequenceFunction("filter", Function, Filter, ["pred", "coll"], "Gives a lazy sequence of the items of coll for which pred is true.");

        // The traditional names are the very same functions.
        Alias("car", "first");
        Alias("cdr", "rest");
    }

    internal static bool IsSeqable(SExprBase value) =>
        value is NilValue or MapValue or SetValue or DotNetObject { Value: System.Collections.IEnumerable }
        || value is ISequence && Sequences.IsSequence(value);

    // How many items one of Lispish's own collections holds, without copying it; null for anything else.
    internal static int? Size(SExprBase value)
    {
        var passed = 0;
        for (; value is ConsSequence cons; passed++) value = (SExprBase)cons.Tail;
        switch (value)
        {
            case List list: return passed + list.Count;
            case VectorValue vector: return passed + vector.Count;
            case VectorTail tail: return passed + tail.Count;
            case MapValue map: return passed + map.Count;
            case SetValue set: return passed + set.Count;
            case LazySeq lazy when passed > 0:
                for (ISequence rest = lazy; rest.TryUncons(out _, out var next); rest = next) passed++;
                return passed;
            default: return null;
        }
    }

    // A .NET collection read as a lazy sequence. It is enumerated afresh every time one is made, and only as far as
    // it is read, so an endless one is no trouble.
    private static ISequence Enumerate(System.Collections.IEnumerable source)
    {
        System.Collections.IEnumerator? items = null;
        LazySeq Next() => new(() =>
        {
            try
            {
                items ??= source.GetEnumerator();
                if (items.MoveNext()) return new ConsSequence(DotNet.ToLispish(items.Current), Next());
                (items as IDisposable)?.Dispose();
                return List.Empty;
            }
            catch (Exception e) when (e is not EvalException)
            {
                throw new EvalException($"Reading a .NET collection failed: {e.Message}", default, e);
            }
        });
        return Next();
    }

    // Putting an item in front never looks inside the sequence, so it doesn't force a lazy one.
    private static SExprBase Cons(SExprBase first, ISequence rest) =>
        rest is List list ? List.Cons(first, list) : new ConsSequence(first, rest);

    // A lazy sequence whose producer counts towards the call depth, as producing one may require producing others.
    internal LazySeq Defer(Func<ISequence> produce, SourcePosition at) => new(() =>
    {
        // It may be read after Eval has returned, and by any thread, and may make delegates.
        var outer = Current;
        Current = this;
        try
        {
            EnterCall(at);
            try
            {
                return produce();
            }
            finally
            {
                _depth--;
            }
        }
        finally
        {
            Current = outer;
        }
    }, at);

    // A function of (something, sequence) that gives a lazy sequence. It needs its call position, for errors raised
    // when the result is later read.
    private void DefineSequenceFunction<T>(
        string name, Func<SExprBase, string, T> read, Func<T, ISequence, SourcePosition, LazySeq> body,
        Parameter[] signature, string doc) =>
        _core.Define(name, new BuiltinFunction(name, (args, at) =>
        {
            if (args.Count != 2) throw EvalException.Misused($"{name} takes exactly two arguments");
            var leading = read(args[0], name); // checked first, so errors are reported in argument order
            return body(leading, AsSequence(args[1], name, 1), at);
        }) { Signature = new CallSignature(name, signature), Doc = doc });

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

    // (map f items) or (map f items more...), where f is given one item from each, until the shortest runs out.
    private void DefineMap() =>
        _core.Define("map", new BuiltinFunction("map", (args, at) =>
        {
            if (args.Count < 2) throw EvalException.Misused("map takes a function and at least one sequence");
            var function = Function(args[0], "map");
            if (args.Count == 2) return Map(function, AsSequence(args[1], "map", 1), at);
            var sources = new ISequence[args.Count - 1];
            for (var i = 0; i < sources.Length; i++) sources[i] = AsSequence(args[i + 1], "map", i + 1);
            return MapAll(function, sources, at);
        })
        {
            Signature = new CallSignature("map", ["f", "coll", "& colls"]),
            Doc = "Gives a lazy sequence of f called with each item of coll. With more colls, f is given one item from each, until the shortest runs out."
        });

    private LazySeq MapAll(SExprBase function, ISequence[] sources, SourcePosition at) => Defer(() =>
    {
        var items = new SExprBase[sources.Length];
        var rests = new ISequence[sources.Length];
        for (var i = 0; i < sources.Length; i++)
        {
            if (!sources[i].TryUncons(out items[i], out rests[i]!)) return List.Empty;
        }

        return new ConsSequence(Invoke(function, items, at), MapAll(function, rests, at));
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
            if (Answer(Invoke(predicate, [first], at), "filter", at)) return new ConsSequence(first, Filter(predicate, rest, at));
            source = rest;
        }

        return List.Empty;
    }, at);

    // (apply function argument... list) as the function and all the arguments it is to be called with.
    private static (SExprBase Function, SExprBase[] Args) Spread(IReadOnlyList<SExprBase> args)
    {
        if (args.Count < 2) throw EvalException.Misused("apply expects (apply function argument... list)");
        var function = Function(args[0], "apply");

        var spread = new System.Collections.Generic.List<SExprBase>();
        for (var i = 1; i < args.Count - 1; i++) spread.Add(args[i]);
        for (var rest = AsSequence(args[^1], "apply", args.Count - 1); rest.TryUncons(out var first, out var next); rest = next)
            spread.Add(first);
        return (function, [..spread]);
    }

    // Calls a Lispish function from C#.
    private SExprBase Invoke(SExprBase function, SExprBase[] args, SourcePosition at, List? call = null)
    {
        if (function is GenericFunction generic)
            return generic.Held.Value is { } kept
                ? InvokeHeld(kept, generic, args, at, call)
                : InvokeMethod(generic, generic.Dispatch(args, at, call), args, at, call);
        if (function is BuiltinFunction builtin) return CallBuiltin(builtin, args, at, call);
        if (function is not ClosureValue closure)
        {
            if (IsLookup(function)) return CallLookup(function, args, at, call);
            closure = (ClosureValue)function; // a built-in that didn't check is reported by the last-resort guard
        }

        var scope = Bind(closure, args, at, call);
        SExprBase result = NilValue.Instance;
        try
        {
            foreach (var expression in closure.Body) result = Eval(expression, scope);
        }
        catch (EvalException e) when (!e.Position.IsKnown && at.IsKnown)
        {
            throw e.At(at);
        }

        if (closure.Returns is not null)
            result = CheckResult(closure.Name ?? "the function", ResultFor(closure, scope), result, closure.Environment, at);
        return closure.Held.Value is { } held ? CheckHeldResult(held, result, at) : result;
    }

    // The arguments are admitted before a method is chosen, as what is admitted may be converted.
    private SExprBase InvokeHeld(Contract held, GenericFunction generic, SExprBase[] args, SourcePosition at, List? call)
    {
        args = AdmitHeld(held, args, call, at);
        return CheckHeldResult(held, InvokeMethod(generic, generic.Dispatch(args, at, call), args, at, call), at);
    }

    private SExprBase InvokeMethod(
        GenericFunction generic, Method method, SExprBase[] args, SourcePosition at, List? call = null)
    {
        args = CheckArguments(generic, args, call, at);
        var result = Invoke(method.Body, args, at, call);
        if (generic.Signature is { Returns: { } returns } signature)
            result = CheckResult(generic.Name, returns, result, signature.Scope, at);
        return IsUserRestMethod(generic, method) ? CheckRest(result, method.Position) : result;
    }

    private static SExprBase Function(SExprBase value, string name) => Function(value, name, 0);

    private static SExprBase Function(SExprBase value, string name, int argument) => IsCallable(value)
        ? value
        : throw EvalException.Blaming($"{name}: expected a function, got {value.ToSyntax()}",
            new Blame(argument, name, "Function", value));

    // Counts beyond long's range are as good as endless.
    private static long WholeNumber(SExprBase value, string name) => value switch
    {
        ByteValue b => b.Value,
        IntValue i => i.Value,
        BigIntValue b => b.Value.Sign < 0 ? 0 : long.MaxValue,
        _ => throw EvalException.Blaming($"{name}: expected a whole number, got {value.ToSyntax()}",
            new Blame(0, name, "Integer", value))
    };

    private void Alias(string alias, string name)
    {
        _core.TryLookup(name, out var value);
        _core.Define(alias, value);
    }

    // The argument is which of the function's this is, or -1 if it is none of them.
    private static ISequence AsSequence(SExprBase value, string name, int argument) => value switch
    {
        ISequence sequence when Sequences.IsSequence(value) => sequence,
        NilValue => List.Empty,
        MapValue map => map.Entries(),
        SetValue set => set.Members(),
        DotNetObject { Value: System.Collections.IEnumerable items } => Enumerate(items),
        _ when argument < 0 => throw new EvalException($"{name}: expected a list, got {value.ToSyntax()}", default),
        _ => throw NotAList(value, name, argument)
    };

    private static EvalException NotAList(SExprBase value, string name, int argument) => EvalException.Blaming(
        $"{name}: expected a list, got {value.ToSyntax()}", new Blame(argument, name, "List", value));
}
