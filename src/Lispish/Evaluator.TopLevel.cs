using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

// The top level can await, as if it were the body of an async function. Eval waits for the result, as it has no one to
// give a task to. EvalAsync gives the task, for a host that has only one thread and so must never wait on it.
public sealed partial class Evaluator
{
    // Whether the code running on this thread was started by EvalAsync.
    [ThreadStatic] private static bool _mustNotWait;

    private HashSet<MacroValue>? _coreMacros;

    /// <summary>
    /// Evaluates in the global environment without ever waiting for a task: where the code awaits one, including in a
    /// file that it loads or requires, the task returned completes when the evaluation does.
    /// </summary>
    public Task<SExprBase> EvalAsync(SExprBase expr) =>
        Started(mustNotWait: true, () => EvalTopAsync(expr, _replScope ?? _global));

    /// <summary><see cref="EvalAll"/>, without ever waiting for a task.</summary>
    public Task<SExprBase> EvalAllAsync(string source) => Started(mustNotWait: true, async () =>
    {
        SExprBase result = NilValue.Instance;
        var expressions = SourceStore.Parse(source);
        DeclareAhead(expressions, _replScope ?? _global);
        foreach (var expression in expressions)
            result = await Carry(EvalTopAsync(expression, _replScope ?? _global));
        return result;
    });

    // Runs as far as the first wait, then puts back what the thread had, and gives the task for the rest.
    private Task<SExprBase> Started(bool mustNotWait, Func<ValueTask<SExprBase>> evaluate)
    {
        ThrowIfDisposed();
        var outer = (Current, _evaluatingFile, _loader, _mustNotWait);
        // Unless it is from within another, it is an evaluation of its own, so requiring what that one is loading
        // waits for it rather than being a cycle.
        if (Current != this) _loader = null;
        (Current, _mustNotWait) = (this, mustNotWait);
        try
        {
            return Detached(evaluate().AsTask());
        }
        finally
        {
            (Current, _evaluatingFile, _loader, _mustNotWait) = outer;
        }
    }

    // What awaits the task must not carry on from inside the evaluation that completes it, where the thread still has
    // what that evaluation had.
    private static Task<SExprBase> Detached(Task<SExprBase> task)
    {
        if (task.IsCompleted) return task;
        var detached = new TaskCompletionSource<SExprBase>(TaskCreationOptions.RunContinuationsAsynchronously);
        task.ContinueWith(done => detached.TrySetFromTask(done), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return detached.Task;
    }

    private async ValueTask<SExprBase> EvalTopAsync(SExprBase expr, Environment env) =>
        (expr is List || IsLiteral(expr)) && MightSuspend(expr, env)
            ? await Carry(EvalAsync(expr, env, tail: false))
            : Eval(expr, env);

    // Eval at the top level. Code with an await in it is run as EvalAsync runs it, and waited for here.
    private SExprBase EvalOrWait(SExprBase expr, Environment env)
    {
        // Awaits remembers its answer, for code that is evaluated again and again. What a macro makes cannot be seen
        // before it is defined, so code that defines one and may wait is run step by step.
        if (expr is not List && !IsLiteral(expr) || !MightSuspend(expr, env) || !Awaits(expr, env)
            || !(MentionsAwaitExpanded(expr, env, orUsing: false)
                || !_mustNotWait && !(expr is List list && Is(list.First, "defmacro")) && DefinesMacro(expr)))
            return Eval(expr, env);
        if (_mustNotWait)
            throw new EvalException(
                "await: cannot wait here, as this file was loaded by a function; load or require it at the top level",
                expr.Position);

        return WaitFor(expr, env);
    }

    // Apart from EvalOrWait, whose every call would otherwise make what the closure here holds.
    private SExprBase WaitFor(SExprBase expr, Environment env)
    {
        // What is awaited must not have to come back to this thread, which is about to be blocked.
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            return Started(mustNotWait: false, () => EvalAsync(expr, env, tail: false)).GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    // Whether a macro of the core library puts an await in what it makes, as <! and select do. One that asks awaits?
    // only does so where what it is given has one already, which is found without it.
    private static bool AddsWaits(MacroValue macro)
    {
        return Any(macro.Body, Waits) && !Any(macro.Body, Asks);

        static bool Waits(string name) => name is "await" or "<!" or ">!";

        static bool Asks(string name) => name == "awaits?";

        // Looked at for every macro of the library as each evaluator starts, so it makes nothing as it goes.
        static bool Any(ImmutableArray<SExprBase> body, Func<string, bool> wanted)
        {
            foreach (var form in body)
                if (Mentions(form, wanted))
                    return true;
            return false;
        }

        static bool Mentions(SExprBase code, Func<string, bool> wanted)
        {
            switch (code)
            {
                case Symbol symbol:
                    return wanted(symbol.Name);
                case List list:
                    for (var rest = list; !rest.IsEmpty; rest = rest.Rest)
                        if (Mentions(rest.First, wanted))
                            return true;
                    return false;
                case VectorValue or MapValue or SetValue:
                    foreach (var item in ItemsIn(code))
                        if (Mentions(item, wanted))
                            return true;
                    return false;
                default:
                    return false;
            }
        }
    }

    // A quick look, so that the macros of code with nothing to wait for are not expanded just to find that out. What
    // is waited for is written in the code, or made by a macro it uses, though few of the core library's macros add a wait
    // of their own. A macro of the program's may make one with any function it calls, so it has to be expanded to know.
    private bool MightSuspend(SExprBase code, Environment env)
    {
        if (_coreMacros is null) return false;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) return false; // Eval will report it
        return code switch
        {
            // load is a function, so has no descriptor to say that it may have to wait.
            Symbol waits when Is(waits, "await") || Is(waits, "load") => true,
            Symbol { Package: null } form when Meaning(form, env) is { MayWait: true } => true,
            Symbol { Package: null } name => (name.Home ?? env).TryLookup(name, out var bound)
                && bound is MacroValue macro && !_coreMacros.Contains(macro),
            // What is quoted is data.
            List { IsEmpty: false } quoted when Is(quoted.First, "quote") => false,
            List list => AnyMightSuspend(list, env),
            VectorValue or MapValue or SetValue => AnyMightSuspend(ItemsIn(code), env),
            _ => false
        };
    }

    // Without a closure over env, which MightSuspend would allocate for every atom that it looks at.
    private bool AnyMightSuspend(IEnumerable<SExprBase> items, Environment env)
    {
        foreach (var item in items)
            if (MightSuspend(item, env))
                return true;
        return false;
    }

    private static bool DefinesMacro(SExprBase code) => code switch
    {
        List { IsEmpty: false } list => !Is(list.First, "quote") && !Is(list.First, "quasiquote")
            && (Is(list.First, "defmacro") || list.Any(DefinesMacro)),
        VectorValue or MapValue or SetValue => ItemsIn(code).Any(DefinesMacro),
        _ => false
    };
}
