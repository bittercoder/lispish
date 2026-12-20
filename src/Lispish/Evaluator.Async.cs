using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Lispish;

// (async-lambda (parameter...) body...) makes a function that gives a .NET task when it is called, and in whose body
// (await task) waits for a task without blocking the thread. define-async, in lib/core, names one.
//
// There are two ways to evaluate. Code that has an await or a using in it, once its macros are expanded, is evaluated
// by EvalAsync, which can be suspended. Everything else is evaluated by Eval as anywhere else, so it costs no more here.
public sealed partial class Evaluator
{
    // Whether a list has an await in it, which means expanding its macros to find out, so is remembered. A macro that
    // is defined later may change the answer.
    private readonly ConditionalWeakTable<List, Awaiting> _awaiting = new();
    private int _macroGeneration;

    private sealed record Awaiting(bool Value, int Generation);

    /// <summary>
    /// What is told of an error in an async function given to a delegate that returns nothing, as there is no task for
    /// it to be in. It is written to standard error unless this is set.
    /// </summary>
    public Action<Exception> UnhandledAsyncError { get; set; } =
        error => Console.Error.WriteLine($"Unhandled error in an async function:\n{DiagnosticRenderer.Render(error, DiagnosticRenderer.ColorsStandardError)}");

    private SExprBase EvalAsyncLambda(List list, Environment env) =>
        AsyncFunction((ClosureValue)EvalLambda(list, env));

    // It is a built-in as far as the rest of the evaluator is concerned: calling it starts the closure.
    private BuiltinFunction AsyncFunction(ClosureValue closure, bool awaitsResult = false) =>
        new(closure.Name ?? "function", (args, at) => StartAsync(closure, args, at, null, awaitsResult))
        {
            Async = closure,
            Start = (args, at, call) => StartAsync(closure, args, at, call, awaitsResult)
        };

    // A method that returns a task and has no await may still have to wait, to dispose of something or to load a file.
    // It is then run as an async function that awaits any task its body gives, so that it gives what it did before.
    internal SExprBase AsyncMethod(SExprBase function) =>
        function is ClosureValue closure
        && closure.Body.Any(e => e is List code && MentionsAwaitExpanded(code, closure.Environment, orUsing: true))
            ? AsyncFunction(closure, awaitsResult: true)
            : function;

    private static EvalException AwaitOutsideAsync(List form) => new(
        "await can only be used in the body of define-async or async-lambda, not in a function or lazy-seq written inside it",
        form.Position);

    // Runs the function as far as its first wait, and gives the task for the rest.
    private DotNetObject StartAsync(
        ClosureValue closure, IReadOnlyList<SExprBase> args, SourcePosition at, List? call, bool awaitsResult)
    {
        var scope = Bind(closure, [..args], at, call);
        var outer = (Current, _evaluatingFile, _loader);
        // Each call is an evaluation of its own, so that two that require a file are not taken for a circle.
        (Current, _loader) = (this, Loading.CalledBy(_loader));
        try
        {
            // The depth is that of the thread's stack, so the call only counts until it first has to wait.
            EnterCall(at);
            // The function has a line of control of its own, which carries on after this call has returned.
            var caller = Debugger?.BeginAsync(closure);
            try
            {
                return new DotNetObject(RunAsync(closure, scope, awaitsResult));
            }
            finally
            {
                Debugger?.ResumeFlow(caller);
                _depth--;
            }
        }
        finally
        {
            (Current, _evaluatingFile, _loader) = outer;
        }
    }

    // .NET code is given what it would be given as an object, and await turns that back.
    private async Task<object?> RunAsync(ClosureValue closure, Environment scope, bool awaitsResult)
    {
        var flow = Debugger.CurrentFlow; // that of this call, which began it
        try
        {
            var last = await Carry(EvalAllButLastAsync(closure.Body, scope));
            var result = await Carry(EvalAsync(last, scope, tail: true));
            if (awaitsResult && TaskOf(result) is { } task)
            {
                try
                {
                    await Resuming(task);
                }
                catch (EvalException e)
                {
                    throw e.Again(default, keepCalls: true);
                }

                result = ResultOf(task);
            }

            return DotNet.Natural(result);
        }
        finally
        {
            Debugger?.EndFlow(flow);
        }
    }

    // Eval for code that may await. It loops in the same way for what is in tail position. "tail" says that the result
    // is that of an async function, so that awaiting a call of another can carry on with its body, and async tail calls
    // use neither stack nor a chain of tasks.
    private async ValueTask<SExprBase> EvalAsync(SExprBase expr, Environment env, bool tail)
    {
        var expansions = 0; // since a function was last called
        (string Name, SourcePosition At)? expanded = null;
        SourcePosition calledAt = default;

        try
        {
            while (true)
            {
                if (IsLiteral(expr))
                    return MentionsAwaitExpanded(expr, env, orUsing: true)
                        ? await Carry(EvalLiteralAsync(expr, env))
                        : Eval(expr, env);
                if (expr is not List list || !Awaits(list, env)) return Eval(expr, env);

                Step();
                Debugger?.Evaluating(list, env);
                var head = list.First;
                if (head is Symbol { Package: null } special && SpecialForms.Contains(special.Name)
                    && !IsRedefined(special, env))
                {
                    switch (special.Name)
                    {
                        case "await":
                            if (list.Count != 2) throw new EvalException("await expects (await task)", list.Position);
                            calledAt = list.Position;
                            // Each await is a reduction of a process, and when its turn is used up it gives way.
                            if (ProcessSystem.Current is { } turn)
                            {
                                turn.CheckDoom();
                                if (turn.Reduce()) await Carry(YieldTurn());
                                turn.CheckDoom();
                            }
                            var operand = ForAsync(true, () => ExpandWhole(list[1], env));

                            // A call of an async function needs no task: its body can be run here.
                            if (tail && operand is List { IsEmpty: false } call && !IsSpecialForm(call.First))
                            {
                                var function = await Carry(EvalAsync(call.First, env, tail: false));
                                var (callee, args, written) = await Carry(Arguments(function, call, env));
                                if (callee is BuiltinFunction { Async: { } next })
                                {
                                    (expr, env) = await Carry(EnterAsync(next, args, call.Position, written));
                                    expanded = null;
                                    expansions = 0;
                                    continue;
                                }

                                return await Carry(AwaitValue(Apply(callee, args, call.Position, written), list.Position));
                            }

                            return await Carry(AwaitValue(await Carry(EvalAsync(operand, env, tail: false)), list.Position));
                        case "if":
                            CheckIf(list, env);
                            expr = Branch(list, await Carry(EvalAsync(list[1], env, tail: false)));
                            continue;
                        case "cond":
                            CheckCond(list, env);
                            expr = NilValue.Instance;
                            for (var clause = list.Rest; !clause.IsEmpty; clause = clause.Rest.Rest)
                            {
                                if (!IsTruthy(await Carry(EvalAsync(clause.First, env, tail: false)))) continue;
                                expr = clause.Rest.First;
                                break;
                            }

                            continue;
                        case "and":
                        case "or":
                            var stopWhen = special.Name == "or";
                            var rest = list.Rest;
                            if (rest.IsEmpty) return stopWhen ? NilValue.Instance : Boolean(true);
                            for (; !rest.Rest.IsEmpty; rest = rest.Rest)
                            {
                                var value = await Carry(EvalAsync(rest.First, env, tail: false));
                                if (IsTruthy(value) == stopWhen) return value;
                            }

                            expr = rest.First;
                            continue;
                        case "do":
                            expr = await Carry(EvalAllButLastAsync(list.Rest, env));
                            continue;
                        case "let":
                            var bindings = LetBindings(list, env);
                            var scope = env;
                            for (var pair = bindings; !pair.IsEmpty; pair = pair.Rest.Rest)
                            {
                                var name = LetName(pair);
                                scope = new Environment(scope);
                                scope.Bind(name.Name,
                                    Named(await Carry(EvalAsync(pair.Rest.First, scope, tail: false)), name.Name));
                            }

                            env = bindings.IsEmpty ? new Environment(env) : scope;
                            expr = await Carry(EvalAllButLastAsync(list.Rest.Rest, env));
                            continue;
                        case "try":
                            return await Carry(EvalTryAsync(list, env));
                        case "using":
                            return await Carry(UsingAsync(UsingBindings(list, env), list.Rest.Rest, env));
                        // These evaluate some of what they hold, once each and in order, so that can be done first.
                        case "throw" when list.Count == 2:
                        case "cast" or "as" when list.Count == 3:
                            return Eval(await Carry(ResolveAsync(list, list.Count - 1, env)), env);
                        case "mutable-dict":
                            return Eval(await Carry(ResolveDictAsync(list, env)), env);
                        case "mutable-set":
                            return Eval(await Carry(ResolveHashSetAsync(list, env)), env);
                        case "new" when list.Count >= 2:
                        case "base" when list.Count >= 3:
                            return Eval(await Carry(ResolveArgumentsAsync(list, 2, env)), env);
                        case "set!" or "add!" or "remove!" when list.Count == 3:
                            return Eval(await Carry(ResolvePlaceAsync(list, env)), env);
                        case "define" when list.Count == 3 && list[1] is Symbol { Package: null } defined:
                            RequireBindable(defined);
                            env.Define(defined.Name,
                                Named(await Carry(EvalAsync(list[2], env, tail: false)), defined.Name));
                            return defined;
                        case "require":
                            return await Carry(RequireAsync(list, env));
                        default:
                            // It may only be here for what it loads, which it can do without waiting.
                            if (!MentionsAwaitExpanded(list, env, orUsing: false)) return Eval(list, env);
                            throw new EvalException($"await is not supported inside {special.Name} yet", list.Position);
                    }
                }

                if (list.Position.IsKnown) calledAt = list.Position;

                if (head is Symbol { Package: null } dotted && dotted.Name.Contains('.')
                    && DotChain(dotted, env) is { Links.Length: > 0 } called)
                {
                    expr = ChainCall(called, list, env);
                    continue;
                }

                var evaluated = await Carry(EvalAsync(head, env, tail: false));
                if (evaluated is MacroValue macro)
                {
                    if (++expansions > MaxExpansions)
                        throw new EvalException($"Macro expansion of {macro.Name} does not end", list.Position);
                    expr = ForAsync(true, () => Expand(macro, list, env));
                    expanded ??= (macro.Name, list.Position);
                    continue;
                }

                var (target, arguments, passed) = await Carry(Arguments(evaluated, list, env));
                return (object)target == _load
                    ? await Carry(LoadAsync(arguments, list.Position))
                    : Apply(target, arguments, list.Position, passed);
            }
        }
        catch (EvalException e) when (expanded is { } m && e.Position == m.At && !e.InExpansion)
        {
            throw e.InExpansionOf(m.Name);
        }
        catch (EvalException e) when (!e.Position.IsKnown && calledAt.IsKnown && !e.IsWithin(env))
        {
            throw e.At(calledAt);
        }
    }

    // Evaluates all but the last of a body, and returns the last, as EvalAllButLast does.
    private async ValueTask<SExprBase> EvalAllButLastAsync(IEnumerable<SExprBase> body, Environment env)
    {
        SExprBase? last = null;
        foreach (var expression in body)
        {
            if (last is not null) await Carry(EvalAsync(last, env, tail: false));
            last = expression;
        }

        return last ?? NilValue.Instance;
    }

    private async ValueTask<SExprBase> EvalBodyAsync(List body, Environment env) =>
        await Carry(EvalAsync(await Carry(EvalAllButLastAsync(body, env)), env, tail: false));

    // EvalTry, for one with an await in it. Nothing in it is in tail position, as the clauses have still to apply.
    private async ValueTask<SExprBase> EvalTryAsync(List form, Environment env)
    {
        var (body, catches, final) = Reading(form, env, ReadTry);
        // Patterns are matched without waiting.
        foreach (var clause in catches)
            if (MentionsAwait(clause.Pattern))
                throw new EvalException("await cannot be used in a catch pattern", clause.Pattern.Position);

        try
        {
            return await Carry(EvalBodyAsync(body, env));
        }
        // The end of a process is not an error for the code in it to handle, though it can clean up after it.
        catch (Exception error) when (!ProcessSystem.CannotBeCaught(error))
        {
            var exception = Thrown(error);
            foreach (var clause in catches)
            {
                if (!Matches(clause.Pattern, exception, env)) continue;
                var scope = CatchScope(clause, exception, env);
                if (clause.When is not null && !IsTruthy(await Carry(EvalAsync(clause.When, scope, tail: false)))) continue;
                try
                {
                    return await Carry(EvalBodyAsync(clause.Body, scope));
                }
                catch (EvalException again) when (again.LeavingCatch(exception))
                {
                    throw; // not reached
                }
            }

            ExceptionDispatchInfo.Throw(error);
            throw; // not reached
        }
        finally
        {
            await Carry(EvalBodyAsync(final, env));
        }
    }

    // The form with one of its items evaluated, so that Eval can do the rest.
    private async ValueTask<List> ResolveAsync(List form, int index, Environment env)
    {
        var items = form.ToArray();
        items[index] = Literal(await Carry(EvalAsync(items[index], env, tail: false)));
        return Rebuild(items, form.Position);
    }

    // The same for the arguments of a .NET member, from the given item on.
    private async ValueTask<List> ResolveArgumentsAsync(List form, int from, Environment env)
    {
        var items = form.ToArray();
        for (var i = from; i < items.Length; i++) items[i] = Literal(await Carry(EvalArgumentAsync(items[i], env)));
        return Rebuild(items, form.Position);
    }

    // For (set! place value), add! and remove!, where the place may have arguments of its own, which come first.
    private async ValueTask<List> ResolvePlaceAsync(List form, Environment env)
    {
        var items = form.ToArray();
        if (items[1] is List { IsEmpty: false, First: Symbol { Package: null } head } place
            && DotNet.IsMemberName(head.Name))
        {
            var resolved = await Carry(ResolveArgumentsAsync(place, 1, env));
            // Eval can no longer see that the struct was read from a member.
            if (form.First is Symbol { Name: "set!" }
                && resolved.Count > 1 && resolved[1] is DotNetObject { Value: ValueType and not Enum }
                    or TypedValue { Value: ValueType and not Enum } && IsMemberUse(place[1], env))
                throw CopyOfStruct(head.Name, form.Position);
            items[1] = resolved;
        }

        items[2] = Literal(await Carry(EvalAsync(items[2], env, tail: false)));
        return Rebuild(items, form.Position);
    }

    // An argument of a .NET member, as EvalArgument gives it: a cast also says which type the member is given.
    private async ValueTask<SExprBase> EvalArgumentAsync(SExprBase argument, Environment env)
    {
        if (argument is not List list || !Awaits(list, env)) return EvalArgument(argument, env);

        var code = ForAsync(true, () => ExpandWhole(argument, env));
        return code is List { Count: 3 } cast && IsCast(cast)
            ? EvalCast(await Carry(ResolveAsync(cast, 2, env)), env)
            : await Carry(EvalAsync(code, env, tail: false));
    }

    // Code that evaluates to the value.
    private static SExprBase Literal(SExprBase value) => value is Symbol or List { IsEmpty: false }
        ? new List(new Symbol("quote"), value)
        : value;

    // The same, placed where the expression it came from was, for an error that blames it.
    private static List LiteralAt(SExprBase value, SExprBase written) =>
        List.Cons(new Symbol("quote"), new List(value), written.Position);

    private static List Rebuild(SExprBase[] items, SourcePosition at) =>
        List.Cons(items[0], new List(items[1..]), at);

    // The function a call makes, with apply replaced by what it describes, and its arguments. Written is the call, if
    // the arguments are still those written in it.
    private async ValueTask<(SExprBase Function, SExprBase[] Args, List? Written)> Arguments(
        SExprBase callee, List call, Environment env)
    {
        if (!IsFunction(callee))
            throw NotAFunction(call, callee);

        var args = new SExprBase[call.Count - 1];
        var count = 0;
        var takesTypes = callee is BuiltinFunction { TakesTypes: true };
        try
        {
            foreach (var argument in call.Rest)
                args[count++] = takesTypes
                    ? await Carry(EvalArgumentAsync(argument, env))
                    : await Carry(EvalAsync(argument, env, tail: false));
        }
        catch (EvalException e) when (takesTypes && count > 1 && IsUnboundMethodArgument(call, count, env))
        {
            throw WithTargetType(e, call, count, args[0], env);
        }

        var written = call;
        while ((object)callee == _apply)
        {
            try
            {
                (callee, args) = Spread(args);
                written = null;
            }
            catch (EvalException error) when (!error.Position.IsKnown)
            {
                throw PlaceIn(error, written, call.Position);
            }
        }

        return (callee, args, written);
    }

    // Carries on with the body of an async function, in place of the one that awaited the call of it.
    private async ValueTask<(SExprBase Last, Environment Scope)> EnterAsync(
        ClosureValue closure, SExprBase[] args, SourcePosition at, List? call)
    {
        var scope = Bind(closure, args, at, call);
        Debugger?.Replace(closure);
        return (await Carry(EvalAllButLastAsync(closure.Body, scope)), scope);
    }

    // Calls a function whose arguments have been evaluated.
    private SExprBase Apply(SExprBase function, SExprBase[] args, SourcePosition at, List? call)
    {
        if (function is BuiltinFunction builtin) return CallBuiltin(builtin, args, at, call);

        EnterCall(at);
        try
        {
            return Invoke(function, args, at, call);
        }
        catch (EvalException e) when (e.LeavingCall(NameOf(function), at))
        {
            throw; // not reached
        }
        finally
        {
            _depth--;
        }
    }

    private static string? NameOf(SExprBase function) =>
        function is GenericFunction generic ? generic.Name : (function as ClosureValue)?.Name;

    // Where Lispish waits for what it is given to await, and so where it carries on, maybe on another thread.
    private async ValueTask<SExprBase> AwaitValue(SExprBase value, SourcePosition at)
    {
        var task = TaskOf(value)
            ?? throw new EvalException($"await expects a Task or ValueTask, got {value.ToSyntax()}", at);
        try
        {
            await Resuming(task);
        }
        // The task keeps its exception, and gives the same one to whatever else awaits it.
        catch (EvalException e)
        {
            throw e.Again(at, keepCalls: true);
        }
        catch (Exception e)
        {
            throw new EvalException($"await: {e.Message}", at, e);
        }

        return ResultOf(task);
    }

    // Every wait on a task that is not Lispish's own goes through this, to take with it what the thread knows about the
    // code being evaluated. The call depth stays behind, as it is that of the thread's stack.
    private Resumption Resuming(Task task) => new(task, this);

    // Lets the other processes that are waiting to run have a turn, and carries on after them.
    private static async ValueTask YieldTurn() => await Task.Yield();

    // Every wait for Lispish's own work goes through this, for the same reason. Work that finishes just before it is
    // awaited, or a host's SynchronizationContext, resumes what follows on a thread that knows nothing of the code.
    //
    // The awaiters hold the evaluator, not what the thread knows, which is taken when something is waiting on them. They
    // are fields of the state machine of every function that awaits, whatever they are used for, so what they hold is
    // paid for by every process that is waiting.
    private CarriedResult<T> Carry<T>(ValueTask<T> work) => new(work, this);

    private CarriedWork Carry(ValueTask work) => new(work, this);

    private readonly record struct ThreadState(
        Evaluator? Evaluator, string? File, SourcePosition? ExpandingAt, Loading? Loader, bool MustNotWait,
        object? DebugFlow)
    {
        // What the thread running now knows, of the code the evaluator is running. Asked for when a wait starts, which
        // is on the thread that has been running the code.
        public static ThreadState Of(Evaluator evaluator) =>
            new(evaluator, _evaluatingFile, _expandingAt, _loader, _mustNotWait, Debugger.CurrentFlow);

        public static ThreadState OfThread =>
            new(Current, _evaluatingFile, _expandingAt, _loader, _mustNotWait, Debugger.CurrentFlow);

        public void Restore()
        {
            (Current, _evaluatingFile, _expandingAt, _loader, _mustNotWait) =
                (Evaluator, File, ExpandingAt, Loader, MustNotWait);
            if (DebugFlow is not null || Debugger.CurrentFlow is not null) Debugger.SetFlow(DebugFlow);
        }

        // Runs what comes after as if on the thread that waited, then puts back what the thread it runs on had, which
        // may be other Lispish code that completed the work.
        public Action Carrying(Action next)
        {
            var mine = this;
            return () =>
            {
                var outer = OfThread;
                mine.Restore();
                try
                {
                    next();
                }
                finally
                {
                    outer.Restore();
                }
            };
        }
    }

    // Awaits the task, and runs what comes after as if on the thread that waited, then puts back what the thread it
    // runs on had, which may be other Lispish code that completed the task.
    private readonly struct Resumption(Task task, Evaluator evaluator) : ICriticalNotifyCompletion
    {
        public Resumption GetAwaiter() => this;
        public bool IsCompleted => task.IsCompleted;
        public void GetResult() => task.GetAwaiter().GetResult();
        public void OnCompleted(Action next) => task.GetAwaiter().OnCompleted(Carrying(next));
        public void UnsafeOnCompleted(Action next) => task.GetAwaiter().UnsafeOnCompleted(Carrying(next));

        private Action Carrying(Action next) => ThreadState.Of(evaluator).Carrying(next);
    }

    private readonly struct CarriedResult<T>(ValueTask<T> work, Evaluator evaluator) : ICriticalNotifyCompletion
    {
        public CarriedResult<T> GetAwaiter() => this;
        public bool IsCompleted => work.IsCompleted;
        public T GetResult() => work.GetAwaiter().GetResult();
        public void OnCompleted(Action next) => work.GetAwaiter().OnCompleted(ThreadState.Of(evaluator).Carrying(next));
        public void UnsafeOnCompleted(Action next) => work.GetAwaiter().UnsafeOnCompleted(ThreadState.Of(evaluator).Carrying(next));
    }

    private readonly struct CarriedWork(ValueTask work, Evaluator evaluator) : ICriticalNotifyCompletion
    {
        public CarriedWork GetAwaiter() => this;
        public bool IsCompleted => work.IsCompleted;
        public void GetResult() => work.GetAwaiter().GetResult();
        public void OnCompleted(Action next) => work.GetAwaiter().OnCompleted(ThreadState.Of(evaluator).Carrying(next));
        public void UnsafeOnCompleted(Action next) => work.GetAwaiter().UnsafeOnCompleted(ThreadState.Of(evaluator).Carrying(next));
    }

    internal static Task? TaskOf(SExprBase value)
    {
        if (value is not DotNetObject { Value: var awaited }) return null;
        return awaited switch
        {
            Task task => task,
            ValueTask task => task.AsTask(),
            _ when awaited.GetType() is { IsGenericType: true } type
                && type.GetGenericTypeDefinition() == typeof(ValueTask<>) =>
                (Task)type.GetMethod(nameof(ValueTask<int>.AsTask))!.Invoke(awaited, null)!,
            _ => null
        };
    }

    // A task with no result may still be a Task<T>, of a type that is private to .NET.
    internal static SExprBase ResultOf(Task task)
    {
        for (var type = task.GetType(); type is not null; type = type.BaseType)
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
                return type.GetGenericArguments()[0].FullName != "System.Threading.Tasks.VoidTaskResult"
                    ? DotNet.ToLispish(type.GetProperty(nameof(Task<int>.Result))!.GetValue(task))
                    : NilValue.Instance;
        return NilValue.Instance;
    }

    private static bool IsSpecialForm(SExprBase head) =>
        head is Symbol { Package: null } symbol && SpecialForms.Contains(symbol.Name);

    private bool Awaits(List code, Environment env)
    {
        var generation = Volatile.Read(ref _macroGeneration);
        if (_awaiting.TryGetValue(code, out var known) && known.Generation == generation) return known.Value;

        var found = MentionsAwaitExpanded(code, env, orUsing: true);
        _awaiting.AddOrUpdate(code, new Awaiting(found, generation));
        return found;
    }

    // Expands macros for code that is, or is not, evaluated by EvalAsync.
    private static T ForAsync<T>(bool forAsync, Func<T> expand)
    {
        var outer = _expandForAsync;
        _expandForAsync = forAsync;
        try
        {
            return expand();
        }
        finally
        {
            _expandForAsync = outer;
        }
    }

    // (awaits? code) says whether there is an await in the code once its macros are expanded. A macro uses it to choose
    // what to expand to, so the names are looked up where the macro was called. In code that EvalAsync runs, a using or
    // a load counts too, as either may have to wait.
    private BooleanValue EvalAwaits(IReadOnlyList<SExprBase> args)
    {
        if (args.Count != 1) throw new EvalException("awaits? takes exactly one argument", default(SourcePosition));

        _expansionAsked = true;
        var found = args[0] is List code && MentionsAwaitExpanded(code, _expandingIn ?? _global, orUsing: _expandingForAsync);
        return Boolean(found);
    }

    private bool MentionsAwaitExpanded(SExprBase code, Environment env, bool orUsing)
    {
        try
        {
            return MentionsAwait(
                ForAsync(orUsing, () => ExpandAll(code, env, ImmutableHashSet<string>.Empty, 0)), orUsing);
        }
        catch (EvalException) // evaluating it will report this, if it gets that far
        {
        }

        // Not in the catch, which runs on top of the stack that may have run out.
        return MentionsAwait(code, orUsing);
    }

    // Whether there is an await in the code itself, rather than in data or in a function written in it.
    private static bool MentionsAwait(SExprBase code, bool orUsing = true)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("The code is nested too deeply", code.Position);
        switch (code)
        {
            case VectorValue vector: return vector.Items.Any(item => MentionsAwait(item, orUsing));
            case SetValue set: return set.Items.Any(item => MentionsAwait(item, orUsing));
            case MapValue map: return map.Items.Any(e => MentionsAwait(e.Key, orUsing) || MentionsAwait(e.Value, orUsing));
        }

        if (code is not List { IsEmpty: false } list) return false;

        return (list.First as Symbol)?.Name switch
        {
            "await" => true,
            // What a using holds may have to be awaited to be disposed of, and a file that is loaded may await.
            "using" or "require" or "load" when orUsing => true,
            // What a macro defined here makes can only be seen once it has been.
            "defmacro" when orUsing => true,
            "quote" or "lambda" or "async-lambda" or "lazy-seq" or "defmacro" or "defrecord" or "defexception"
                or "defclass" or "definterface" or "reify" or "defgeneric" or "defmethod" or "defprotocol"
                or "extend" => false,
            "define" when list.Count >= 2 && list[1] is List => false,
            "quasiquote" => list.Rest.Any(item => UnquotesAwait(item, orUsing)),
            _ => list.Any(item => MentionsAwait(item, orUsing))
        };
    }

    private static bool UnquotesAwait(SExprBase template, bool orUsing) =>
        template is List { IsEmpty: false } list
        && (list.First is Symbol { Name: "unquote" or "unquote-splicing" }
            ? list.Rest.Any(item => MentionsAwait(item, orUsing))
            : list.Any(item => UnquotesAwait(item, orUsing)));
}
