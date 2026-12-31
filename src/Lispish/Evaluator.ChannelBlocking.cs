namespace Lispish;

// <!! and >!!, which wait by blocking the thread, so that they work in any function and not only where await does.
public sealed partial class Evaluator
{
    private void DefineBlockingTakeAndPut()
    {
        DefineBuiltin("<!!", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("<!! takes a channel");
            var channel = ChanArgument("<!!", args, 0);
            return Blocked("<!!", "nothing has been put on this channel",
                token => channel.TakeAsync(token).AsTask());
        },
            signature: ["ch"], doc: "Takes the next value of the channel, blocking the thread until there is one, and gives nil once it is closed and drained. It works in any function, without await. In a go block, an async function or a process prefer <!, which waits without holding a thread.");
        DefineBuiltin(">!!", args =>
        {
            if (args.Count != 2) throw EvalException.Misused(">!! takes a channel and a value");
            var channel = ChanArgument(">!!", args, 0);
            var value = Value(">!!", args, 1);
            return Blocked(">!!", "this channel has no room for the value",
                token => channel.PutAsync(value, token).AsTask());
        },
            signature: ["ch", "value"], doc: "Puts the value on the channel, blocking the thread while there is no room, and is true once it is accepted, or false if the channel is closed. A value cannot be nil. It works in any function, without await. In a go block, an async function or a process prefer >!, which waits without holding a thread.");
    }

    // Blocks until the task completes. A host that must not be blocked has it cancelled by withdraw instead.
    private static Task<T> BlockOn<T>(CancellationTokenSource withdraw, Func<CancellationToken, Task<T>> start)
    {
        var task = Bound(withdraw.Token, start);
        if ((_mustNotWait || OperatingSystem.IsBrowser()) && !task.IsCompleted) withdraw.Cancel();

        // Processes share threads, so one that blocks has another thread run the rest until it can carry on.
        var process = ProcessSystem.Current;
        if (process is not null && !task.IsCompleted)
        {
            process.Mailbox.Scheduler.Block(() => ((IAsyncResult)task).AsyncWaitHandle.WaitOne());
            // Ended while it waited, which is why the wait is over: it runs no more.
            if ((process.Reason ?? process.Doom) is { } ended) throw new ProcessExit(ended);
        }

        return task;
    }

    private static SExprBase Blocked<T>(string name, string whyItWaits, Func<CancellationToken, Task<T>> start,
        string? instead = null)
    {
        RefuseWaitInTransaction(name);
        // A host with one thread must never be blocked, so what cannot be done at once is withdrawn.
        using var withdraw = new CancellationTokenSource();
        var task = BlockOn(withdraw, start);
        Exception failed;
        try
        {
            task.GetAwaiter().GetResult();
            return ResultOf(task);
        }
        catch (Exception e)
        {
            failed = e;
        }

        // Thrown from out here, as a stack trace gives the line of the try for what a catch block throws.
        if (withdraw.IsCancellationRequested && failed is OperationCanceledException)
            throw EvalException.Blaming($"{name}: cannot block here, and {whyItWaits}",
                new Blame(0, name, "", NilValue.Instance)
                {
                    Fault = ("Cannot block here", whyItWaits),
                    Hint = $"Use {instead ?? name[..^1]} in an async function or a go block, which waits without blocking."
                });
        var blame = new Blame(0, name, "", NilValue.Instance)
        {
            Fault = ("Channel closed with an error", $"this channel was closed with: {failed.Message}"),
            Hint = "The error was given to close!. To handle it, put a try around the take."
        };
        throw EvalException.Blaming($"{name}: {failed.Message}", blame, failed);
    }
}
