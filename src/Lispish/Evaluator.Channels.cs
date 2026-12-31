using System.Collections.Immutable;

namespace Lispish;

/// <summary>A channel as Lispish sees it. It is a value that can be shared between processes: what it holds is only ever changed through its own operations.</summary>
/// <remarks>
/// A stage, or <c>select</c>, that has to register handlers on the channel itself takes <see cref="Chan"/> from here.
/// </remarks>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record ChanValue(Chan Chan) : AtomBase
{
    internal override string KindName => "Channel";

    public override string ToSyntax() => Chan.Kind == ChanBufferKind.Rendezvous || Chan.Kind == ChanBufferKind.Promise
        ? $"#<chan {Chan.Kind.ToString().ToLowerInvariant()}>"
        : $"#<chan {Chan.Kind.ToString().ToLowerInvariant()} {Chan.Capacity}>";

    // A channel is the same as itself only.
    public bool Equals(ChanValue? other) => other is not null && ReferenceEquals(Chan, other.Chan);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Chan);
}

public sealed partial class Evaluator
{
    /// <summary>The channel a Lispish value is, or null if it is not one.</summary>
    public static Chan? ChanOf(SExprBase value) => (value as ChanValue)?.Chan;

    private static Chan ChanArgument(string name, IReadOnlyList<SExprBase> args, int index) =>
        index < args.Count && args[index] is ChanValue channel
            ? channel.Chan
            : throw EvalException.Blaming(
                $"{name}: expected a channel, got {(index < args.Count ? args[index].ToSyntax() : "nothing")}",
                new Blame(index, name, "Channel", index < args.Count ? args[index] : NilValue.Instance)
                {
                    Hint = index < args.Count && args[index] is DotNetObject { Value: Task }
                        ? "A go block and an async function give a task, not a channel. Wait for it with await, as in (await (go ...))."
                        : null
                });

    // The channel of a built-in that changes it, which a transaction cannot do.
    private static Chan ChanToChange(string name, IReadOnlyList<SExprBase> args, int index)
    {
        RefuseInTransaction(name);
        return ChanArgument(name, args, index);
    }

    private static SExprBase Value(string name, IReadOnlyList<SExprBase> args, int index) =>
        args[index] is NilValue
            ? throw EvalException.Blaming(
                $"{name}: nil cannot be put on a channel, as nil is what a closed channel gives",
                new Blame(index, name, "a value other than nil", args[index])
                {
                    Fault = ("Nil on a channel", $"{name}: nil cannot be put on a channel, as nil is what a closed channel gives"),
                    Hint = "To say there is no more, close the channel with close!."
                })
            : args[index];

    // The names are what each is defined as, and what its errors call it.
    private void DefineTakeAndPut(string take, string takeShown, string put, string putShown)
    {
        DefineBuiltin(take, args =>
        {
            if (args.Count is < 1 or > 2) throw EvalException.Misused($"{takeShown} takes a channel and optionally a CancellationToken");
            var channel = ChanToChange(takeShown, args, 0);
            return new DotNetObject(Bound(TokenArgument(takeShown, args, 1), token => channel.TakeAsync(token).AsTask()));
        },
            signature: ["ch", "[token]"], doc: "Gives a task for the next value of the channel (cancelled, if it is still waiting when the CancellationToken is cancelled or the process that started it ends), which is nil once it is closed and drained. A channel closed with an error throws it once it is drained. (<! ch) awaits it.");
        DefineBuiltin(put, args =>
        {
            if (args.Count is < 2 or > 3) throw EvalException.Misused($"{putShown} takes a channel, a value and optionally a CancellationToken");
            var channel = ChanToChange(putShown, args, 0);
            var value = Value(putShown, args, 1);
            return new DotNetObject(Bound(TokenArgument(putShown, args, 2), token => channel.PutAsync(value, token).AsTask()));
        },
            signature: ["ch", "value", "[token]"], doc: "Gives a task for putting the value on the channel (cancelled, withdrawing the put, if the CancellationToken is cancelled or the process that started it ends while it waits), which waits while there is no room, and is true once it is accepted, or false if the channel is closed. A value cannot be nil. (>! ch value) awaits it.");
    }

    private void DefineChannels()
    {
        DefineChannelSelect();
        DefineBlockingTakeAndPut();
        DefineBuiltin("chan", MakeChannel,
            signature: [(Parameter)"[n [:drop | :slide]]" with { Type = Choices.ChannelPolicies }],
            doc: "Makes a channel. With no size it has no buffer, and a put waits for a take; (chan n) has a buffer of n; (chan n :drop) drops a new value when the buffer is full, and (chan n :slide) drops the oldest.");
        DefineBuiltin("promise-chan", args => args.Count == 0
            ? new ChanValue(Chan.Promise())
            : throw EvalException.Misused("promise-chan takes no arguments"),
            signature: [], doc: "Makes a channel that is given one value, which every take gives, before and after it arrives. Later puts are accepted and forgotten.");
        DefineBuiltin("chan?", args => Boolean(One("chan?", args) is ChanValue),
            signature: ["x"], doc: "True if x is a channel.");

        DefineTakeAndPut("chan-take", "chan-take", "chan-put", "chan-put");
        // What <! and >! expand to, so that an error names what was written.
        DefineTakeAndPut("%<!", "<!", "%>!", ">!");
        DefineBuiltin("offer!", args =>
        {
            if (args.Count != 2) throw EvalException.Misused("offer! takes a channel and a value");
            var channel = ChanToChange("offer!", args, 0);
            return Boolean(channel.TryPut(Value("offer!", args, 1)));
        },
            signature: ["ch", "value"], doc: "Puts the value on the channel if that needs no waiting, and says whether it did.");
        DefineBuiltin("poll!", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("poll! takes a channel");
            var channel = ChanToChange("poll!", args, 0);
            var status = channel.TryTake(out var value);
            if (status == ChanTakeStatus.Faulted) throw new EvalException($"poll!: the channel was closed with an error: {channel.Error!.Message}", default, channel.Error);
            return status == ChanTakeStatus.Taken ? DotNet.ToLispish(value) : NilValue.Instance;
        },
            signature: ["ch"], doc: "Takes a value from the channel if there is one without waiting, and gives it, or nil.");
        DefineBuiltin("close!", args =>
        {
            if (args.Count is < 1 or > 2) throw EvalException.Misused("close! takes a channel and optionally an error");
            var channel = ChanToChange("close!", args, 0);
            return Boolean(channel.Close(args.Count == 2 ? ErrorOf(args[1]) : null));
        },
            signature: ["ch", "[error]"], doc: "Closes the channel, and says whether this closed it. Values already in it can still be taken. Given an exception (or a message), the takers are given that error once the channel is drained. With no error, the takers get nil once it is drained.");
        DefineBuiltin("chan-drop!", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("chan-drop! takes a channel");
            ChanToChange("chan-drop!", args, 0).CountDropped();
            return NilValue.Instance;
        },
            signature: ["ch"], doc: "Counts an item that was meant for the channel and thrown away, such as one that could not be put because it was closed. It shows in the :dropped and :in totals of chan-info.");
        DefineBuiltin("timeout", args =>
        {
            if (args is not [IntValue { Value: var ms }] || ms < 0)
                throw args is [var only]
                    ? BadOperand("timeout takes a number of milliseconds", 0, "timeout", only,
                        "this is not a number of milliseconds, 0 or more", "Give the milliseconds, as in (timeout 200).")
                    : EvalException.Misused("timeout takes a number of milliseconds");
            var channel = Chan.Rendezvous();
            if (ms == 0) channel.Close();
            else _ = Task.Delay(TimeSpan.FromMilliseconds(Math.Min(ms, uint.MaxValue - 2L))).ContinueWith(static (_, c) => ((Chan)c!).Close(), channel,
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return new ChanValue(channel);
        },
            signature: ["ms"], doc: "Makes a channel that closes after ms milliseconds, so a take from it waits that long and gives nil.");
        DefineBuiltin("chan-info", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("chan-info takes a channel");
            var channel = ChanArgument("chan-info", args, 0);
            var snapshot = channel.Snapshot();
            return Info(snapshot);
        },
            signature: ["ch"], doc: "Gives a map of the state of the channel: :kind, :capacity, :count (buffered), :pending-puts, :pending-takes, :closed?, :error, and the totals :in, :out and :dropped.");
    }

    private static MapValue Info(ChanSnapshot s) => new(ImmutableDictionary<SExprBase, SExprBase>.Empty
        .Add(new KeywordValue("kind"), new KeywordValue(s.Kind.ToString().ToLowerInvariant()))
        .Add(new KeywordValue("capacity"), Numbers.Int(s.Capacity))
        .Add(new KeywordValue("count"), Numbers.Int(s.Count))
        .Add(new KeywordValue("pending-puts"), Numbers.Int(s.PendingPuts))
        .Add(new KeywordValue("pending-takes"), Numbers.Int(s.PendingTakes))
        .Add(new KeywordValue("closed?"), Boolean(s.IsClosed))
        .Add(new KeywordValue("error"), s.Error is null ? NilValue.Instance : DotNet.ToLispish(s.Error))
        .Add(new KeywordValue("in"), Numbers.Int(s.TotalIn))
        .Add(new KeywordValue("out"), Numbers.Int(s.TotalOut))
        .Add(new KeywordValue("dropped"), Numbers.Int(s.TotalDropped)));

    private static Exception ErrorOf(SExprBase error) => error switch
    {
        DotNetObject { Value: Exception exception } => exception,
        StringValue message => new InvalidOperationException(message.Value),
        _ => throw new EvalException($"close!: expected an exception or a message, got {error.ToSyntax()}", default)
    };

    private static EvalException BadOperand(
        string message, int argument, string function, SExprBase actual, string label, string hint) =>
        EvalException.Blaming(message,
            new Blame(argument, function, "", actual) { Fault = ("Bad argument", label), Hint = hint });

    private static SExprBase MakeChannel(IReadOnlyList<SExprBase> args)
    {
        if (args.Count == 0) return new ChanValue(Chan.Rendezvous());
        const string usage = "chan takes a size, and optionally :drop or :slide";
        if (args.Count > 2) throw EvalException.Misused(usage);
        if (args[0] is not IntValue { Value: >= 0 and <= int.MaxValue } size)
            throw BadOperand(usage, 0, "chan", args[0], "this is not a buffer size, 0 or more",
                "Give the number of values the channel holds, as in (chan 10).");
        var count = (int)size.Value;
        if (args.Count == 1) return new ChanValue(count == 0 ? Chan.Rendezvous() : Chan.Fixed(count));
        if (count == 0)
            throw BadOperand("chan: a dropping or sliding channel needs a buffer of at least 1", 0, "chan", args[0],
                "a dropping or sliding channel needs a buffer of at least 1", "Give it room, as in (chan 1 :drop).");
        return args[1] switch
        {
            KeywordValue { Name: "drop" } => new ChanValue(Chan.Dropping(count)),
            KeywordValue { Name: "slide" } => new ChanValue(Chan.Sliding(count)),
            _ => throw BadOperand($"chan: expected {Choices.ChannelPolicies.Spelled()}, got {args[1].ToSyntax()}", 1, "chan", args[1],
                "chan has no such policy", "Use :drop to drop a new value when it is full, or :slide to drop the oldest.")
        };
    }
}
