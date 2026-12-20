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
        StopProcesses();
        lock (_methodIds) DefinedMethods.Release(_methodIds);
        foreach (var (link, _) in _links) link.Cut();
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

    internal bool IsDisposed => _disposed;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal bool HasLiveProcesses => _processes is { HasAny: true };
}
