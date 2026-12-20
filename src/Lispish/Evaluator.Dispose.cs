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
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal bool HasLiveProcesses => _processes is { HasAny: true };
}
