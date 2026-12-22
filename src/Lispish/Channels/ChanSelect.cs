namespace Lispish;

/// <summary>One operation of a <see cref="ChanSelect"/>: a take from a channel, or a put of a value to it.</summary>
/// <param name="Channel">The channel.</param>
/// <param name="PutValue">The value to put, or null for a take.</param>
public readonly record struct ChanOp(Chan Channel, object? PutValue = null)
{
    /// <summary>True for a put.</summary>
    public bool IsPut => PutValue is not null;
}

/// <summary>
/// How a choice ended: the operation that won (-1 for the default), and its outcome. For a take the outcome is the value, or
/// null when the channel was closed and drained; for a put it is true or false (the channel was closed).
/// </summary>
public readonly record struct ChanSelectResult(int Index, object? Value);

/// <summary>Chooses between several channel operations so that exactly one of them happens.</summary>
public static class ChanSelect
{
    /// <summary>
    /// Offers every operation at once with one shared <see cref="ChanCommit"/>, so the channels complete at most one, and the
    /// rest are withdrawn. Where more than one is ready, the first in order wins with <paramref name="priority"/>, and a
    /// random one otherwise. With <paramref name="useDefault"/> the result is index -1 if nothing was ready at once. A take
    /// from a channel closed with an error faults the task with that error.
    /// </summary>
    public static Task<ChanSelectResult> Run(IReadOnlyList<ChanOp> ops, bool priority, bool useDefault, CancellationToken cancellationToken = default)
    {
        var commit = new ChanCommit();
        var source = new TaskCompletionSource<ChanSelectResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handlers = new object[ops.Count];
        var order = new int[ops.Count];
        for (var i = 0; i < order.Length; i++) order[i] = i;
        if (!priority) Random.Shared.Shuffle(order);

        void Withdraw()
        {
            for (var i = 0; i < handlers.Length; i++)
                switch (handlers[i])
                {
                    case SelectPut put: ops[i].Channel.Unregister(put); break;
                    case SelectTake take: ops[i].Channel.Unregister(take); break;
                }
        }

        void Won(int index, object? value, Exception? error)
        {
            if (error is not null) source.TrySetException(error); else source.TrySetResult(new ChanSelectResult(index, value));
            Withdraw();
        }

        foreach (var i in order)
        {
            if (!commit.IsActive) break;
            var channel = ops[i].Channel;
            var index = i;
            if (ops[i].IsPut)
            {
                var put = new SelectPut(commit, ops[i].PutValue!, accepted => Won(index, accepted, null));
                handlers[i] = put;
                channel.RegisterPut(put);
            }
            else
            {
                var take = new SelectTake(commit, result => Won(index, result.Value, result.Status == ChanTakeStatus.Faulted ? result.Error : null));
                handlers[i] = take;
                channel.RegisterTake(take);
            }
        }

        // Nothing was ready at once: with a default that is the result, unless a partner arrived in the meantime and won.
        if (useDefault && commit.TryClaim()) Won(-1, null, null);
        else if (!commit.IsActive) Withdraw();
        else if (cancellationToken.CanBeCanceled)
        {
            var registration = cancellationToken.Register(() =>
            {
                if (!commit.TryClaim()) return;
                Withdraw();
                source.TrySetCanceled(cancellationToken);
            }, useSynchronizationContext: false);
            source.Task.ContinueWith(static (_, r) => ((CancellationTokenRegistration)r!).Dispose(), registration,
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        return source.Task;
    }

    private sealed class SelectPut(ChanCommit commit, object value, Action<bool> done) : ChanPutHandler(commit, value)
    {
        public override void Complete(bool accepted) => done(accepted);
    }

    private sealed class SelectTake(ChanCommit commit, Action<ChanTakeResult> done) : ChanTakeHandler(commit)
    {
        public override void Complete(ChanTakeResult result) => done(result);
    }
}
