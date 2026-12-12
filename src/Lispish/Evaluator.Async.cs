using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Lispish;

// (async-lambda (parameter...) body...) makes a function that gives a .NET task when it is called, and in whose body
// (await task) waits for a task without blocking the thread. define-async, in core.lsp, names one.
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

    private SExprBase EvalAsyncLambda(List list, Environment env) =>
        AsyncFunction((ClosureValue)EvalLambda(list, env));

    // It is a built-in as far as the rest of the evaluator is concerned: calling it starts the closure.
    private BuiltinFunction AsyncFunction(ClosureValue closure) =>
        new(closure.Name ?? "function", (args, at) => StartAsync(closure, args, at)) { Async = closure };

    private static EvalException AwaitOutsideAsync(List form) => new(
        "await can only be used in the body of define-async or async-lambda, not in a function written inside it",
        form.Position);

    // Runs the function as far as its first wait, and gives the task for the rest.
    private DotNetObject StartAsync(ClosureValue closure, IReadOnlyList<SExprBase> args, SourcePosition at)
    {
        var scope = Bind(closure, [..args], at);
        var outer = Current;
        Current = this;
        try
        {
            // The depth is that of the thread's stack, so the call only counts until it first has to wait.
            EnterCall(at);
            try
            {
                return new DotNetObject(RunAsync(closure, scope));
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
    }

    // .NET code is given what it would be given as an object, and await turns that back.
    private async Task<object?> RunAsync(ClosureValue closure, Environment scope)
    {
        var last = await EvalAllButLastAsync(closure.Body, scope);
        return DotNet.Natural(await EvalAsync(last, scope, tail: true));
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
                if (expr is not List list || !Awaits(list, env)) return Eval(expr, env);

                var head = list.First;
                if (head is Symbol { Package: null } special && SpecialForms.Contains(special.Name))
                {
                    switch (special.Name)
                    {
                        case "await":
                            if (list.Count != 2) throw new EvalException("await expects (await task)", list.Position);
                            calledAt = list.Position;
                            var operand = ExpandWhole(list[1], env);

                            // A call of an async function needs no task: its body can be run here.
                            if (tail && operand is List { IsEmpty: false } call && !IsSpecialForm(call.First))
                            {
                                var function = await EvalAsync(call.First, env, tail: false);
                                var (callee, args) = await Arguments(function, call, env);
                                if (callee is BuiltinFunction { Async: { } next })
                                {
                                    (expr, env) = await EnterAsync(next, args, call.Position);
                                    expanded = null;
                                    continue;
                                }

                                return await AwaitValue(Apply(callee, args, call.Position), list.Position);
                            }

                            return await AwaitValue(await EvalAsync(operand, env, tail: false), list.Position);
                        case "if":
                            CheckIf(list);
                            expr = Branch(list, await EvalAsync(list[1], env, tail: false));
                            continue;
                        case "cond":
                            CheckCond(list);
                            expr = NilValue.Instance;
                            for (var clause = list.Rest; !clause.IsEmpty; clause = clause.Rest.Rest)
                            {
                                if (!IsTruthy(await EvalAsync(clause.First, env, tail: false))) continue;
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
                                var value = await EvalAsync(rest.First, env, tail: false);
                                if (IsTruthy(value) == stopWhen) return value;
                            }

                            expr = rest.First;
                            continue;
                        case "do":
                            expr = await EvalAllButLastAsync(list.Rest, env);
                            continue;
                        case "let":
                            var bindings = LetBindings(list);
                            var scope = env;
                            for (var pair = bindings; !pair.IsEmpty; pair = pair.Rest.Rest)
                            {
                                var name = LetName(pair);
                                scope = new Environment(scope);
                                scope.Bind(name.Name,
                                    Named(await EvalAsync(pair.Rest.First, scope, tail: false), name.Name));
                            }

                            env = bindings.IsEmpty ? new Environment(env) : scope;
                            expr = await EvalAllButLastAsync(list.Rest.Rest, env);
                            continue;
                        case "try":
                            return await EvalTryAsync(list, env);
                        case "using":
                            return await UsingAsync(UsingBindings(list), list.Rest.Rest, env);
                        case "define" when list.Count == 3 && list[1] is Symbol { Package: null } defined:
                            RequireBindable(defined);
                            env.Define(defined.Name,
                                Named(await EvalAsync(list[2], env, tail: false), defined.Name));
                            return defined;
                        default:
                            throw new EvalException($"await is not supported inside {special.Name} yet", list.Position);
                    }
                }

                if (list.Position.IsKnown) calledAt = list.Position;

                var evaluated = await EvalAsync(head, env, tail: false);
                if (evaluated is MacroValue macro)
                {
                    if (++expansions > MaxExpansions)
                        throw new EvalException($"Macro expansion of {macro.Name} does not end", list.Position);
                    expr = Expand(macro, list);
                    expanded ??= (macro.Name, list.Position);
                    continue;
                }

                var (target, arguments) = await Arguments(evaluated, list, env);
                return Apply(target, arguments, list.Position);
            }
        }
        catch (EvalException e) when (expanded is { } m && e.Position == m.At && !e.InExpansion)
        {
            throw new EvalException($"{e.Detail} (in expansion of {m.Name})", e.Position, e.InnerException)
            {
                InExpansion = true
            };
        }
        catch (EvalException e) when (!e.Position.IsKnown && calledAt.IsKnown)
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
            if (last is not null) await EvalAsync(last, env, tail: false);
            last = expression;
        }

        return last ?? NilValue.Instance;
    }

    private async ValueTask<SExprBase> EvalBodyAsync(List body, Environment env) =>
        await EvalAsync(await EvalAllButLastAsync(body, env), env, tail: false);

    // EvalTry, for one with an await in it. Nothing in it is in tail position, as the clauses have still to apply.
    private async ValueTask<SExprBase> EvalTryAsync(List form, Environment env)
    {
        var (body, catches, final) = ReadTry(form, env);
        // Patterns are matched without waiting.
        foreach (var clause in catches)
            if (MentionsAwait(clause.Pattern))
                throw new EvalException("await cannot be used in a catch pattern", clause.Pattern.Position);

        try
        {
            return await EvalBodyAsync(body, env);
        }
        catch (Exception error)
        {
            var exception = Thrown(error);
            foreach (var clause in catches)
            {
                if (!Matches(clause.Pattern, exception, env)) continue;
                var scope = CatchScope(clause, exception, env);
                if (clause.When is null || IsTruthy(await EvalAsync(clause.When, scope, tail: false)))
                    return await EvalBodyAsync(clause.Body, scope);
            }

            ExceptionDispatchInfo.Throw(error);
            throw; // not reached
        }
        finally
        {
            await EvalBodyAsync(final, env);
        }
    }

    // The function a call makes, with apply replaced by what it describes, and its arguments.
    private async ValueTask<(SExprBase Function, SExprBase[] Args)> Arguments(
        SExprBase callee, List call, Environment env)
    {
        if (!IsFunction(callee))
            throw new EvalException($"Not a function: {call.First.ToSyntax()}", call.First.Position);

        var args = new SExprBase[call.Count - 1];
        var count = 0;
        var takesTypes = callee is BuiltinFunction { TakesTypes: true };
        foreach (var argument in call.Rest)
            args[count++] = takesTypes && !(argument is List code && Awaits(code, env))
                ? EvalArgument(argument, env)
                : await EvalAsync(argument, env, tail: false);

        while ((object)callee == _apply)
        {
            try
            {
                (callee, args) = Spread(args);
            }
            catch (EvalException error) when (!error.Position.IsKnown)
            {
                throw error.At(call.Position);
            }
        }

        return (callee, args);
    }

    // Carries on with the body of an async function, in place of the one that awaited the call of it.
    private async ValueTask<(SExprBase Last, Environment Scope)> EnterAsync(
        ClosureValue closure, SExprBase[] args, SourcePosition at)
    {
        var scope = Bind(closure, args, at);
        return (await EvalAllButLastAsync(closure.Body, scope), scope);
    }

    // Calls a function whose arguments have been evaluated.
    private SExprBase Apply(SExprBase function, SExprBase[] args, SourcePosition at)
    {
        if (function is BuiltinFunction builtin) return CallBuiltin(builtin, args, at);

        EnterCall(at);
        try
        {
            return Invoke(function, args, at);
        }
        finally
        {
            _depth--;
        }
    }

    // The one place where Lispish waits, so where it carries on, maybe on another thread.
    private static async ValueTask<SExprBase> AwaitValue(SExprBase value, SourcePosition at)
    {
        var task = TaskOf(value)
            ?? throw new EvalException($"await expects a Task or ValueTask, got {value.ToSyntax()}", at);
        try
        {
            await task;
        }
        catch (Exception e) when (e is not EvalException)
        {
            throw new EvalException($"await: {e.Message}", at, e);
        }

        return ResultOf(task);
    }

    private static Task? TaskOf(SExprBase value)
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
    private static SExprBase ResultOf(Task task)
    {
        for (var type = task.GetType(); type is not null; type = type.BaseType)
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
                return type.GetGenericArguments()[0].IsVisible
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

        bool found;
        try
        {
            found = MentionsAwait(ExpandAll(code, env, ImmutableHashSet<string>.Empty, 0));
        }
        catch (EvalException) // evaluating it will report this, if it gets that far
        {
            found = MentionsAwait(code);
        }

        _awaiting.AddOrUpdate(code, new Awaiting(found, generation));
        return found;
    }

    // Whether there is an await in the code itself, rather than in data or in a function written in it.
    private static bool MentionsAwait(SExprBase code)
    {
        if (code is not List { IsEmpty: false } list) return false;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("The code is nested too deeply", code.Position);

        return (list.First as Symbol)?.Name switch
        {
            "await" or "using" => true, // what a using holds may have to be awaited to be disposed of
            "quote" or "lambda" or "async-lambda" or "lazy-seq" or "defmacro" or "defrecord" or "defexception"
                or "defclass" or "definterface" or "reify" or "defgeneric" or "defmethod" or "defprotocol"
                or "extend" => false,
            "define" when list.Count >= 2 && list[1] is List => false,
            "quasiquote" => list.Rest.Any(UnquotesAwait),
            _ => list.Any(MentionsAwait)
        };
    }

    private static bool UnquotesAwait(SExprBase template) =>
        template is List { IsEmpty: false } list
        && (list.First is Symbol { Name: "unquote" or "unquote-splicing" }
            ? list.Rest.Any(MentionsAwait)
            : list.Any(UnquotesAwait));
}
