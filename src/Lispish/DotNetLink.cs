namespace Lispish;

/// <summary>
/// What a delegate calls its function through. .NET may hold the delegate long after the evaluator is disposed, so it
/// reaches the evaluator only by way of this, which is then cleared.
/// </summary>
internal sealed class DotNetLink(Evaluator evaluator, SExprBase function)
{
    private sealed record Target(Evaluator Evaluator, SExprBase Function);

    // Both are read at once, as a delegate may be called while the evaluator is being disposed.
    private volatile Target? _target = new(evaluator, function);

    public bool TryGet(out Evaluator evaluator, out SExprBase function)
    {
        var target = _target;
        (evaluator, function) = (target?.Evaluator!, target?.Function!);
        return target is not null && !target.Evaluator.IsDisposed;
    }

    public void Cut() => _target = null;
}
