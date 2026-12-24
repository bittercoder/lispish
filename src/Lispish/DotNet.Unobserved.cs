using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Lispish;

// Whether what a callback throws would be seen by anything, or would only end the process.
internal static partial class DotNet
{
    // The delegates that have been added to events.
    private static readonly ConditionalWeakTable<Delegate, object> Handlers = new();

    // What .NET starts a thread, a pool work item or a timer with. None of them catches an error for anyone.
    private static readonly HashSet<string> Starters =
    [
        "System.Threading.Thread", "System.Threading.ThreadPool", "System.Threading.ThreadPoolWorkQueue",
        "System.Threading.PortableThreadPool", "System.Threading.ExecutionContext",
        "System.Threading.QueueUserWorkItemCallback", "System.Threading.QueueUserWorkItemCallbackDefaultContext",
        "System.Threading.QueueUserWorkItemCallback`1", "System.Threading.QueueUserWorkItemCallbackDefaultContext`1",
        "System.Threading._ThreadPoolWaitOrTimerCallback", "System.Threading.TimerQueue",
        "System.Threading.TimerQueueTimer",
        // It collects what its callbacks throw, but where a timer cancelled it there is nothing to give that to.
        "System.Threading.CancellationTokenSource"
    ];

    // Asked while the exception is being handled, when whoever called the delegate is still on the stack. An error is
    // only kept from a caller that is known not to be able to act on it, so that work which failed never looks done.
    // That is so when there is nothing under the delegate but what starts a thread, or when it is an event handler,
    // which whatever raised the event is not expected to catch from, and no task is running it to keep the error.
    private static bool NothingWouldSee(Delegate handler, Func<object?[], object?> call)
    {
        var frames = new StackTrace().GetFrames().Select(f => f.GetMethod()).ToList();
        // What is compiled for the delegate has no type.
        var callers = frames.Skip(frames.FindLastIndex(m => m == call.Method) + 1)
            .Select(m => m?.DeclaringType)
            .OfType<Type>()
            .Select(Outermost)
            .ToList();
        return callers.All(t => Starters.Contains(t.FullName!))
            || Handlers.TryGetValue(handler, out _)
            && !callers.Any(t => t.Namespace == "System.Threading.Tasks"
                || t.FullName!.StartsWith("System.Runtime.CompilerServices.Async", StringComparison.Ordinal));
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        return type;
    }
}
