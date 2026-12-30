namespace Lispish;

// Adapters between channels and System.Threading.Channels, IAsyncEnumerable and CancellationToken. The pumps they start end
// when the evaluator is disposed.
public sealed partial class Evaluator
{
    private readonly CancellationTokenSource _adapters = new();

    private void StopAdapters() => _adapters.Cancel();

    private static object DotNetArgument(string name, IReadOnlyList<SExprBase> args, int index, string expected) =>
        index < args.Count && args[index] is DotNetObject { Value: { } value }
            ? value
            : throw EvalException.Blaming(
                $"{name}: expected {expected}, got {(index < args.Count ? args[index].ToSyntax() : "nothing")}",
                new Blame(index, name, expected, index < args.Count ? args[index] : NilValue.Instance));

    // A channel operation started in a process is withdrawn when the process ends, as well as when the caller's own token is
    // cancelled. A value a withdrawn take had not yet been given stays on the channel; one it had been given is lost with the
    // process, as a message is.
    private static Task<T> Bound<T>(CancellationToken user, Func<CancellationToken, Task<T>> start)
    {
        var lifetime = ProcessSystem.Current?.Lifetime ?? default;
        if (!lifetime.CanBeCanceled) return start(user);
        if (!user.CanBeCanceled) return start(lifetime);
        var linked = CancellationTokenSource.CreateLinkedTokenSource(user, lifetime);
        Task<T> task;
        try { task = start(linked.Token); }
        catch { linked.Dispose(); throw; }
        task.ContinueWith(static (_, s) => ((CancellationTokenSource)s!).Dispose(), linked,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    private static CancellationToken TokenArgument(string name, IReadOnlyList<SExprBase> args, int index) =>
        index >= args.Count ? CancellationToken.None
        : args[index] is DotNetObject { Value: CancellationToken token } ? token
        : throw EvalException.Blaming($"{name}: expected a CancellationToken, got {args[index].ToSyntax()}",
            new Blame(index, name, "CancellationToken", args[index]));

    private static Chan BufferedChan(string name, IReadOnlyList<SExprBase> args, int index)
    {
        if (index >= args.Count) return Chan.Rendezvous();
        if (args[index] is not IntValue { Value: >= 0 and <= int.MaxValue } size)
            throw new EvalException($"{name}: the buffer is a number of values, got {args[index].ToSyntax()}", default);
        return size.Value == 0 ? Chan.Rendezvous() : Chan.Fixed((int)size.Value);
    }

    private static T Adapt<T>(Func<T> adapt)
    {
        try { return adapt(); }
        catch (ArgumentException e) { throw new EvalException(e.Message, default, e); }
    }

    private void DefineChannelInterop()
    {
        DefineBuiltin("->reader", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("->reader takes a channel");
            return new DotNetObject(Adapt(() => ChanAdapters.Reader(ChanArgument("->reader", args, 0))));
        },
            signature: ["ch"], doc: "Gives a System.Threading.Channels.ChannelReader<object> over the channel. Its items are the values taken, as .NET values; Completion finishes when the channel is closed and drained, and faults with the error it was closed with. A promise channel has no reader.");
        DefineBuiltin("->writer", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("->writer takes a channel");
            return new DotNetObject(ChanAdapters.Writer(ChanArgument("->writer", args, 0)));
        },
            signature: ["ch"], doc: "Gives a System.Threading.Channels.ChannelWriter<object> over the channel. WriteAsync waits for room (so it applies backpressure), and TryComplete closes the channel, with the error if one is given. WaitToWriteAsync finishes true when a write would be accepted at once: there is room in the buffer, or, with no buffer, a taker is waiting.");
        DefineBuiltin("->async-seq", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("->async-seq takes a channel");
            return new DotNetObject(ChanAdapters.AsyncSeq(ChanArgument("->async-seq", args, 0)));
        },
            signature: ["ch"], doc: "Gives an IAsyncEnumerable<object> of the values taken from the channel, until it is closed and drained, so C# can await foreach it. Each enumeration takes values from the same channel.");
        DefineBuiltin("chan-token", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("chan-token takes a channel");
            return new DotNetObject(ChanAdapters.TokenOf(ChanArgument("chan-token", args, 0)));
        },
            signature: ["ch"], doc: "Gives a CancellationToken that is cancelled when the channel is closed, for any .NET API that takes one.");
        DefineBuiltin("chan-from-token", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("chan-from-token takes a CancellationToken");
            return new ChanValue(ChanAdapters.FromToken(TokenArgument("chan-from-token", args, 0)));
        },
            signature: ["token"], doc: "Makes a channel that closes when the CancellationToken is cancelled, so it can be used with select and timeouts.");
        DefineBuiltin("from-reader", args =>
        {
            RefuseInTransaction("from-reader");
            if (args.Count is < 1 or > 2) throw EvalException.Misused("from-reader takes a ChannelReader and optionally a buffer size");
            var reader = DotNetArgument("from-reader", args, 0, "a ChannelReader");
            var chan = BufferedChan("from-reader", args, 1);
            _ = Adapt(() => ChanAdapters.PumpFromReader(reader, chan, _adapters.Token));
            return new ChanValue(chan);
        },
            signature: ["reader", "[buffer]"], doc: "Makes a channel fed from a ChannelReader<T>. Items are put as the channel has room (the buffer, default none, is how far ahead the reader is read); the channel is closed when the reader completes, and closed with the error if the reader faults. It stops, leaving the reader alone, when the channel is closed or the evaluator is disposed.");
        DefineBuiltin("from-async-seq", args =>
        {
            RefuseInTransaction("from-async-seq");
            if (args.Count is < 1 or > 2) throw EvalException.Misused("from-async-seq takes an IAsyncEnumerable and optionally a buffer size");
            var sequence = DotNetArgument("from-async-seq", args, 0, "an IAsyncEnumerable");
            var chan = BufferedChan("from-async-seq", args, 1);
            _ = Adapt(() => ChanAdapters.PumpFromAsyncSeq(sequence, chan, _adapters.Token));
            return new ChanValue(chan);
        },
            signature: ["sequence", "[buffer]"], doc: "Makes a channel fed from an IAsyncEnumerable<T>, which is closed when the sequence ends (or with its error). The buffer, default none, is how far ahead the sequence is read. Closing the channel stops the enumeration.");
        DefineBuiltin("to-writer", args =>
        {
            RefuseInTransaction("to-writer");
            if (args.Count is < 2 or > 3) throw EvalException.Misused("to-writer takes a channel, a ChannelWriter and optionally :keep-open");
            var chan = ChanArgument("to-writer", args, 0);
            var writer = DotNetArgument("to-writer", args, 1, "a ChannelWriter");
            if (args.Count == 3 && args[2] is not KeywordValue { Name: "keep-open" })
                throw NotA(2, "to-writer", ":keep-open", args[2]);
            var keepOpen = args.Count == 3;
            return new DotNetObject(Adapt(() => ChanAdapters.PumpToWriter(chan, writer, keepOpen, _adapters.Token)));
        },
            signature: ["ch", "writer", "[:keep-open]"], doc: "Writes each value taken from the channel to a ChannelWriter<T>, waiting while it has no room, and completes the writer when the channel is closed and drained (with the error if it was closed with one) unless :keep-open. If the writer refuses a value the channel is closed with that error. Gives the pump's task.");
    }
}
