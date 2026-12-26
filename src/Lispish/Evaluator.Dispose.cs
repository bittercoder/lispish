using System.Reflection;
using System.Runtime.CompilerServices;

namespace Lispish;

// An evaluator that a host is finished with is disposed: its processes end, it runs no more code, and what .NET holds
// that would call into it is cut from it, so that the evaluator can be collected.
public sealed partial class Evaluator : IDisposable
{
    private volatile bool _disposed;

    /// <summary>
    /// Ends every process and stops this evaluator from running any more code. Code that another thread is already
    /// running is not interrupted.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAdapters();
        StopProcesses();
        DropUnseenFailures();
        lock (_methodIds) DefinedMethods.Release(_methodIds);
        foreach (var (link, _) in _links) link.Cut();
        Unsubscribe();
        lock (_flowMetricsLock) _flowMetrics?.Dispose();
        try
        {
            // After the processes, which may be using what an extension holds.
            DisposeExtensions();
        }
        finally
        {
            UnloadTypes();
        }
    }

    // The entries of this evaluator's named classes, which the classes keep for as long as the process lasts.
    private readonly System.Collections.Generic.List<int> _methodIds = [];

    internal void Owns(int methodId)
    {
        lock (_methodIds) _methodIds.Add(methodId);
    }

    // The links of this evaluator's delegates, held weakly so that one goes when its delegate does.
    private readonly ConditionalWeakTable<DotNetLink, object?> _links = new();

    internal DotNetLink LinkForDotNet(SExprBase function)
    {
        var link = new DotNetLink(this, function);
        _links.Add(link, null);
        return link;
    }

    // The handlers that add! gave to events. The object with the event is held weakly, as it may not outlive the
    // evaluator.
    private sealed record Subscription(EventInfo Event, WeakReference<object>? Receiver, Delegate Handler)
    {
        public bool IsGone => Receiver is not null && !Receiver.TryGetTarget(out _);

        public bool Is(EventInfo found, object? receiver, Delegate handler) =>
            Event == found && Handler == handler
            && (Receiver is null ? receiver is null : Receiver.TryGetTarget(out var held) && held == receiver);
    }

    private readonly System.Collections.Generic.List<Subscription> _subscriptions = [];

    internal void Subscribed(EventInfo found, object? receiver, Delegate handler, bool add)
    {
        lock (_subscriptions)
        {
            if (add)
            {
                _subscriptions.RemoveAll(s => s.IsGone);
                _subscriptions.Add(new(found, receiver is null ? null : new(receiver), handler));
                return;
            }

            var index = _subscriptions.FindLastIndex(s => s.Is(found, receiver, handler));
            if (index >= 0) _subscriptions.RemoveAt(index);
        }
    }

    private void Unsubscribe()
    {
        lock (_subscriptions)
        {
            foreach (var subscription in _subscriptions)
            {
                object? receiver = null;
                if (subscription.Receiver is not null && !subscription.Receiver.TryGetTarget(out receiver)) continue;
                try
                {
                    subscription.Event.RemoveMethod!.Invoke(receiver, [subscription.Handler]);
                }
                catch (TargetInvocationException)
                {
                    // The object may itself be finished with. Its handler does nothing from here on anyway.
                }
            }

            _subscriptions.Clear();
        }
    }

    internal bool IsDisposed => _disposed;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal bool HasLiveProcesses => _processes is { HasAny: true };
}
