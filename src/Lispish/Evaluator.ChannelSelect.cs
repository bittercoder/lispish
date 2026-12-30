using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    private void DefineChannelSelect()
    {
        DefineBuiltin("alts", args => StartAlts("alts", args, withIndex: false),
            signature: ["ops", "[:priority true]", "[:default value]"],
            doc: "Waits for the first of several channel operations, and gives a task for [value channel]. Each of ops (a list or vector) is a channel to take from, or a [channel value] pair to put. For a take, value is what was taken, or nil if the channel was closed and drained; for a put it is true, or false if the channel was closed. Exactly one operation happens, and if the process that started it ends first none does. When several are ready one is chosen at random, or the first with :priority true. With :default, if none is ready at once the result is [value :default] without waiting. A channel closed with an error throws it.");
        DefineBuiltin("%alts", args => StartAlts("select", args, withIndex: true),
            signature: ["ops", "[:priority true]", "[:default value]"],
            doc: "Like alts, but gives [index value channel], where index is the position in ops of the operation that happened, or -1 for the default. It is what select expands to.");
    }

    private static EvalException NothingToWaitFor(string name, string message) => new(message, default)
    {
        Explain = _ => new Diagnostic("Nothing to wait for")
        {
            Primary = new Label(default, $"{name} has no operation here"),
            Hint = name == "select"
                ? "Write a clause for each operation, as in (select ((<! in) x x) (:default nil))."
                : "Put a channel in the list, as in (alts (list ch))."
        }
    };

    private static DotNetObject StartAlts(string name, IReadOnlyList<SExprBase> args, bool withIndex)
    {
        RefuseInTransaction(name);
        var usage = $"{name} takes a list of operations, and optionally :priority and :default";
        if (args.Count == 0) throw EvalException.Misused(usage);
        if (args[0] is not (NilValue or List or LazySeq or ConsSequence or VectorValue))
            throw NotA(0, name, "a list of operations", args[0], $"Put the operations in a list, as in ({name} (list ch)).");
        var channels = new List<ChanValue>();
        var ops = new List<ChanOp>();
        if (args[0] is NilValue) throw NothingToWaitFor(name, $"{name} needs at least one operation");
        for (var rest = (ISequence)args[0]; rest.TryUncons(out var op, out rest);)
        {
            if (op is ChanValue take) { channels.Add(take); ops.Add(new ChanOp(take.Chan)); continue; }
            if (op is ISequence pair && op is not NilValue
                && pair.TryUncons(out var first, out var tail) && first is ChanValue target
                && tail.TryUncons(out var value, out var end) && !end.TryUncons(out _, out _))
            {
                if (value is NilValue) throw new EvalException($"{name}: nil cannot be put on a channel, as nil is what a closed channel gives", default);
                channels.Add(target);
                ops.Add(new ChanOp(target.Chan, value));
                continue;
            }
            throw new EvalException($"{name}: an operation is a channel to take from, or a [channel value] pair to put, got {op.ToSyntax()}", default);
        }
        if (ops.Count == 0 && !args.Skip(1).Any(a => a is KeywordValue { Name: "default" })) throw NothingToWaitFor(name, $"{name} needs at least one operation, or a :default");
        var priority = false;
        var useDefault = false;
        SExprBase fallback = NilValue.Instance;
        for (var i = 1; i < args.Count; i += 2)
        {
            if (i + 1 >= args.Count) throw new EvalException($"{name}: the option {args[i].ToSyntax()} has no value", default);
            switch (args[i])
            {
                case KeywordValue { Name: "priority" }: priority = args[i + 1] is not (NilValue or BooleanValue { Value: false }); break;
                case KeywordValue { Name: "default" }: useDefault = true; fallback = args[i + 1]; break;
                default: throw new EvalException($"{name}: expected :priority or :default, got {args[i].ToSyntax()}", default);
            }
        }
        var chosen = Bound(default, token => ChanSelect.Run(ops, priority, useDefault, token));
        return new DotNetObject(chosen.ContinueWith(static (task, state) =>
        {
            var (ops, channels, withIndex, fallback) = ((List<ChanOp>, List<ChanValue>, bool, SExprBase))state!;
            var result = task.GetAwaiter().GetResult();
            SExprBase value, channel;
            if (result.Index < 0) (value, channel) = (fallback, new KeywordValue("default"));
            else
            {
                value = ops[result.Index].IsPut ? Boolean((bool)result.Value!) : DotNet.ToLispish(result.Value);
                channel = channels[result.Index];
            }
            return (object?)new VectorValue(withIndex
                ? [Numbers.Int(result.Index), value, channel]
                : [value, channel]);
        }, (ops, channels, withIndex, fallback), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default));
    }
}
