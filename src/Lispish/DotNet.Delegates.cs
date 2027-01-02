using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Lispish;

// A Lispish function given to a parameter that takes a delegate is wrapped in one.
internal static partial class DotNet
{
    internal static bool IsFunction(SExprBase value) => value is BuiltinFunction or ClosureValue or GenericFunction;

    private static readonly ConcurrentDictionary<Type, MethodInfo?> Signatures = new();

    private static MethodInfo? Signature(Type type) => !IsFixed(type) ? FindSignature(type)
        : Signatures.GetOrAdd(type, static t => FindSignature(t));

    private static MethodInfo? FindSignature(Type type) =>
        typeof(Delegate).IsAssignableFrom(type) && !type.IsAbstract ? type.GetMethod("Invoke") : null;

    private static bool TryConvertToDelegate(SExprBase function, Type target, out Converted converted)
    {
        converted = default;
        if (!CanBeDelegate(function, target, out var cost)) return false;
        converted = new(DelegateFor(function, target, Evaluator.HeldKey(function, out var scope), scope), cost);
        return true;
    }

    // Apart from making one, which takes an evaluator that checking before running does not have.
    private static bool CanBeDelegate(SExprBase function, Type target, out int cost)
    {
        cost = 0;
        if (Signature(target) is not { } signature) return false;

        var parameters = signature.GetParameters();
        if (parameters.Any(p => p.ParameterType.IsByRef || p.ParameterType.IsByRefLike)) return false;
        var lookup = Evaluator.IsLookup(Evaluator.Unheld(function));
        if (lookup)
        {
            // A Comparison would be given two items to order, which a lookup cannot do.
            var (required, most) = Evaluator.LookupArity(Evaluator.Unheld(function));
            if (parameters.Length < required || parameters.Length > most || IsComparison(target)) return false;
        }

        var async = (function as BuiltinFunction)?.Async;
        if ((function as ClosureValue ?? async) is { } closure
            && (closure.TakesMore
                ? parameters.Length < closure.Required
                : parameters.Length < closure.Required || parameters.Length > closure.Required + closure.OptionalCount))
            return false;

        // As in C#, an async function would rather be a delegate that gives a task with a result, then one that gives a
        // task, then one that gives an object, and only then one that gives nothing.
        var preference = 0;
        if (async is not null)
        {
            var returns = signature.ReturnType;
            if (TaskValue(returns) is { } value) preference = value == typeof(void) ? 1 : 0;
            else if (returns == typeof(void)) preference = 3;
            else if (returns.IsAssignableFrom(typeof(Task<object>))) preference = 2;
            else return false;
        }

        // A built-in may take any number of arguments, so the delegate with the fewest parameters is preferred.
        // A lookup is also a value, so where a parameter takes it as it is, that one is chosen.
        cost = (lookup ? ObjectCost : 0) + 5 + parameters.Length + preference;
        return true;
    }

    private static bool IsComparison(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Comparison<>);

    // The delegates of one function, by delegate type and what it is held to. Those held to a where test are kept no longer
    // than the scope that the test reads.
    private sealed class Delegates
    {
        public readonly Dictionary<(Type, string?), Delegate> Always = new();
        public readonly ConditionalWeakTable<Environment, Dictionary<(Type, string?), Delegate>> Tested = new();
    }

    // The delegate of an event handler has no held key, so that remove! finds it however the function is held by then.
    private static Delegate DelegateFor(SExprBase function, Type type, string? held, Environment? scope = null)
    {
        var evaluator = Evaluator.Current
            ?? throw new EvalException("A delegate can only be made while code is being evaluated", default);

        // One delegate per function, delegate type and what the function is held to, as each has its own checks. It calls
        // into its evaluator, and a function for a .NET method is shared by them all.
        var made = PerEvaluator<SExprBase, Delegates>.GetOrAdd(Evaluator.Unheld(function), evaluator, static _ => new());
        lock (made)
        {
            var kept = scope is null ? made.Always : made.Tested.GetValue(scope, static _ => new());
            if (!kept.TryGetValue((type, held), out var existing))
                kept[(type, held)] = existing = MakeDelegate(evaluator, function, type);
            return existing;
        }
    }

    private static Delegate MakeDelegate(Evaluator evaluator, SExprBase function, Type type)
    {
        var signature = Signature(type)!;
        var returns = signature.ReturnType;

        var wrap = TaskResult(returns).Wrap;
        // Not the evaluator or the function, which the delegate must not hold once the evaluator is disposed.
        var link = evaluator.LinkForDotNet(function);
        Delegate? self = null;
        Func<object?[], object?>? call = null;
        call = args =>
        {
            // What returns nothing may be a callback that nothing catches the errors of, so it does nothing.
            if (!link.TryGet(out var evaluator, out var function))
                return returns == typeof(void) ? null : throw Disposed();

            try
            {
                // With no evaluation on this thread, there may be no .NET caller either that could catch what is thrown.
                if (returns == typeof(void) && Evaluator.Current is null && evaluator.UnhandledCallbackError is { } report)
                {
                    try
                    {
                        var started = evaluator.CallFromDotNet(function, args.Select(ToLispish).ToArray());
                        if (function is BuiltinFunction { Async: not null }) Report(evaluator, Evaluator.TaskOf(started)!);
                    }
                    catch (Exception e) when (!ProcessSystem.CannotBeCaught(e) && !StoppedByDisposal(e, evaluator))
                    {
                        if (!NothingWouldSee(self!, call!)) throw;
                        report(e);
                    }

                    return null;
                }

                var result = evaluator.CallFromDotNet(function, args.Select(ToLispish).ToArray());
                if (returns == typeof(void) && function is BuiltinFunction { Async: not null })
                    Report(evaluator, Evaluator.TaskOf(result)!);
                return TaskValue(returns) is not null && Evaluator.TaskOf(result) is not null
                    ? wrap(result)
                    : FromDelegate(result, returns);
            }
            catch (Exception e) when (returns == typeof(void) && StoppedByDisposal(e, evaluator))
            {
                return null;
            }
        };

        return self = DelegateFactory(type, signature)(call);
    }

    // Whether code was stopped because its evaluator was disposed while it ran. A callback that returns nothing may be on
    // a thread where nothing catches that, and .NET would end the process.
    private static bool StoppedByDisposal(Exception error, Evaluator evaluator)
    {
        if (!evaluator.IsDisposed) return false;
        for (Exception? e = error; e is not null; e = e.InnerException)
            if (e is ObjectDisposedException) return true;
        return false;
    }

    // Compiling is slow, and a function made afresh, such as one written inside a loop, would otherwise compile again
    // each time. So what is compiled is a factory for the delegate type, which any function's call can be given to.
    private static readonly ConcurrentDictionary<Type, Func<Func<object?[], object?>, Delegate>> DelegateFactories = new();

    private static Func<Func<object?[], object?>, Delegate> DelegateFactory(Type type, MethodInfo signature) =>
        IsFixed(type)
            ? DelegateFactories.GetOrAdd(type, static (t, s) => CompileFactory(t, s), signature)
            : CompileFactory(type, signature);

    private static Func<Func<object?[], object?>, Delegate> CompileFactory(Type type, MethodInfo signature)
    {
        var returns = signature.ReturnType;
        var call = Expression.Parameter(typeof(Func<object?[], object?>));
        var parameters = signature.GetParameters().Select(p => Expression.Parameter(p.ParameterType)).ToArray();
        Expression body = Expression.Invoke(call,
            Expression.NewArrayInit(typeof(object), parameters.Select(p => Expression.Convert(p, typeof(object)))));
        body = returns == typeof(void) ? Expression.Block(typeof(void), body) : Expression.Convert(body, returns);
        return Expression.Lambda<Func<Func<object?[], object?>, Delegate>>(
            Expression.Convert(Expression.Lambda(type, body, parameters), typeof(Delegate)), call).Compile();
    }

    // Nothing waits for an async function given to a delegate that returns nothing. C# would end the process if it
    // failed, which is too much for a REPL or a server, so the error is reported instead, and never thrown to whoever
    // called the delegate.
    private static void Report(Evaluator evaluator, Task task) => task.ContinueWith(
        failed => evaluator.UnhandledAsyncError(
            failed.Exception?.InnerException ?? new TaskCanceledException(failed)),
        CancellationToken.None,
        TaskContinuationOptions.NotOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    // What a function returned, as the delegate's return type. A bool has to be true or false.
    private static object? FromDelegate(SExprBase result, Type type)
    {
        if (type == typeof(void)) return null;
        if (type == typeof(bool)) return Evaluator.Answer(result, "a .NET delegate", default);
        if (TryConvert(result, type, out var converted)) return converted.Value;
        throw Refused($"A delegate returning {NameOf(type)} was given {result.ToSyntax()}", result, type);
    }
}
