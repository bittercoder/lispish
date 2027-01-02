using System.Runtime.ExceptionServices;

namespace Lispish;

public sealed partial class Evaluator
{
    // As many as Clojure allows. Only something that commits to the same trefs on every attempt reaches it.
    private const int TransactionAttempts = 10_000;

    private void DefineTransactions()
    {
        DefineTransactionChecks();
        DefineIsolation();
        DefineBuiltin("tref", (args, at) =>
        {
            if (args.Count == 0) throw EvalException.Misused("tref takes a value, then options");
            RequireTransactional("tref", args[0], at);
            var cell = new TRefCell(args[0]);
            SetValidatorOption("tref", args, cell.Watching, cell.Value, at);
            return cell;
        },
            signature: ["value", "&key", "validator", "meta"], doc: "Makes a tref, a value that dosync changes, so that several can be changed together or not at all. The value should be immutable. A validator is asked before each commit.");
        DefineBuiltin("tref?", args => Boolean(One("tref?", args) is TRefCell),
            signature: ["x"], doc: "True if x is a tref.");
        DefineBuiltin("tref-conflicts", args => One("tref-conflicts", args) is TRefCell cell
                ? Numbers.Int(cell.Conflicts)
                : throw EvalException.Blaming($"tref-conflicts: expected a tref, got {args[0].ToSyntax()}",
                    new Blame(0, "tref-conflicts", "a tref", args[0])
                    {
                        Hint = "Pass the tref itself, without @, as in (tref-conflicts total)."
                    }),
            signature: ["tref"], doc: "How many times a transaction has had to run again, or work a commute! out again, because another commit changed this tref. Compare two readings to find the trefs that transactions contend for.");
        DefineBuiltin("retry", (args, at) =>
        {
            if (args.Count != 0) throw EvalException.Misused("retry takes no arguments");
            var transaction = RequireTransaction("retry: there is no transaction to run again", at,
                "Call retry inside dosync, after reading the tref that it should wait for.");
            if (transaction.Running == Transaction.Phase.Validator)
                throw Wrong("retry: a validator cannot wait", at, "A validator that retries",
                    "a validator only says yes or no", "Check the value in the dosync, and call retry there.");
            if (transaction.Running == Transaction.Phase.Commute)
                throw Wrong("retry: a commute! function cannot wait", at, "A commute that retries",
                    "this function only makes a new value",
                    "Read the tref with @ in the dosync, call retry there, and change it with swap!.");
            transaction.Retry(at);
            return NilValue.Instance;
        },
            signature: [], doc: "Gives up this attempt at the transaction, and runs it again once a tref it has read changes. Use it in dosync when the values read will not do yet.");
        DefineBuiltin("%attempt-dosync", (args, at) =>
        {
            var body = args[0];
            var deadlines = (args[1] as DotNetObject)?.Value as Dictionary<Transaction.TimeLimit, long>;
            var snapshot = args[2] is BooleanValue { Value: true };
            var (result, retried) = Attempt(() => Invoke(body, [], at), snapshot, at, deadlines);
            // [nil result nil], or [the-wait nil deadlines] for a retry.
            SExprBase wait = retried is null ? NilValue.Instance : new DotNetObject(Bound(default, retried.Changed));
            SExprBase later = retried?.Deadlines is { } kept ? new DotNetObject(kept) : NilValue.Instance;
            return VectorValue.Of([wait, result, later]);
        });
        DefineBuiltin("%or-else", (args, at) =>
        {
            var transaction = RequireTransaction("or-else: there is no transaction to run it in", at,
                "Put it inside dosync, as in (dosync (or-else (take-one a) (take-one b))).");
            for (var i = 0; i < args.Count - 1; i++)
                if (transaction.TryBranch(() => Invoke(args[i], [], at), out var taken))
                    return taken;
            // The last branch's retry is the whole transaction's.
            return Invoke(args[^1], [], at);
        });
        DefineBuiltin("%or-else-after", (args, at) =>
        {
            var transaction = RequireTransaction("or-else: there is no transaction to run it in", at,
                "Put it inside dosync, as in (dosync (or-else (take-one a) (after 1000 :none))).");
            var (wait, late) = (args[0], args[1]);
            var milliseconds = TimeLimit(wait, at);
            var limit = transaction.NextLimit(at);
            for (var i = 2; i < args.Count; i++)
                if (transaction.TryBranch(() => Invoke(args[i], [], at), out var taken))
                    return taken;
            if (milliseconds is { } given && transaction.Expired(limit, given)) return Invoke(late, [], at);
            transaction.Retry(at);
            return NilValue.Instance;
        });
        DefineBuiltin("%after-commit", (args, at) =>
        {
            var transaction = RequireTransaction("after-commit: there is no transaction to wait for", at,
                "Write after-commit inside dosync, or leave it out to run the code now.");
            var function = args[0];
            transaction.AfterCommit.Add(() => Invoke(function, [], at));
            return NilValue.Instance;
        });
    }

    // Runs the body of a dosync, or joins the transaction that is already running.
    internal SExprBase Transact(Func<SExprBase> body, bool? isolation, SourcePosition at)
    {
        if (Transaction.Current is { } outer)
        {
            // Joining it would give less than was asked for.
            if (isolation == false && outer.IsSnapshot)
                throw Wrong("dosync: cannot be :serializable inside a :snapshot transaction, which it would be part of", at,
                    "Isolation not possible here", "the transaction around this has snapshot isolation",
                    "Leave :isolation :snapshot off the outer dosync, or call this outside it.");
            return body();
        }

        var snapshot = isolation == true;

        Dictionary<Transaction.TimeLimit, long>? deadlines = null;
        while (true)
        {
            var (result, retried) = Attempt(body, snapshot, at, deadlines);
            if (retried is null) return result;
            deadlines = retried.Deadlines;
            BlockUntil(retried, at);
        }
    }

    // Commits the body's transaction and does what was waiting for that. If it called retry, there is no result, and the
    // transaction says when it is worth running again.
    private (SExprBase Result, Transaction? Retried) Attempt(
        Func<SExprBase> body, bool snapshot, SourcePosition at, Dictionary<Transaction.TimeLimit, long>? deadlines)
    {
        var outcome = Transaction.Run(body, snapshot, this, at, TransactionAttempts, deadlines);
        if (outcome.Retried) return (NilValue.Instance, outcome.Transaction);

        var committed = outcome.Transaction;
        if (committed.Sends.Count != 0 || committed.AfterCommit.Count != 0 || outcome.Changes is not null)
            FinishCommit(committed, outcome.Changes, at);
        committed.Recycle();
        return (outcome.Result, null);
    }

    // Apart from Attempt, so that a commit with nothing left to do doesn't pay for the closure.
    private void FinishCommit(Transaction committed, List<Committed>? changes, SourcePosition at) => RunAll([
        .. committed.Sends,
        .. (changes ?? []).Select(change => (Action)(() => Notify(change.Cell, change.Cell.Watching, change.Old, change.New, at))),
        .. committed.AfterCommit
    ]);

    internal void ValidateCommit(TRefCell cell, SExprBase value, SourcePosition at) =>
        Validate("dosync", cell.Watching, value, at);

    internal EvalException GivingUp(SourcePosition at) =>
        Wrong($"dosync: gave up after {TransactionAttempts} attempts, as other code kept changing the trefs it uses", at,
            "The transaction could not commit", "every attempt at this was overtaken",
            "Make the body shorter, or look for code in it that waits for another transaction on the same trefs.");

    internal EvalException NothingToWaitFor(SourcePosition at) =>
        Wrong("retry: nothing was read, so no change could wake it", at,
            "A retry that would wait forever", "no tref was read before this",
            "Read a tref with @ first, and call retry when its value will not do.");

    // The milliseconds of an after branch, or null for no limit, as in receive.
    private static long? TimeLimit(SExprBase wait, SourcePosition at) => wait switch
    {
        NilValue => null,
        IntValue { Value: >= 0 and <= MaxWait } n => n.Value,
        IntValue { Value: > MaxWait } => throw EvalException.Blaming(
            "or-else: after is too long to wait, as a timer counts up to 49 days",
            new Blame(0, "or-else", "a number of milliseconds, up to 49 days", wait) { Sort = "form" }),
        _ => throw EvalException.Blaming(
            $"or-else: after expects a number of milliseconds, 0 or more, got {wait.ToSyntax()}",
            new Blame(0, "or-else", "a number of milliseconds, 0 or more", wait) { Sort = "form" })
    };

    private static void BlockUntil(Transaction retried, SourcePosition at)
    {
        using var withdraw = new CancellationTokenSource();
        try
        {
            // No async method between the wait and its task, which would carry on where this thread is blocked.
            BlockOn(withdraw, retried.Changed).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (withdraw.IsCancellationRequested)
        {
            throw Wrong("dosync: cannot block here, and this retry has to wait for a tref to change", at,
                "Cannot block here", "this would block until another transaction commits",
                "Use (await (dosync-async ...)), which waits without blocking.");
        }
    }

    // The transaction has committed, so one that throws does not stop the rest. The first to throw is what is thrown.
    private void RunAll(Action[] actions)
    {
        ExceptionDispatchInfo? failed = null;
        foreach (var action in actions)
        {
            try
            {
                action();
            }
            catch (Exception e) when (failed is null)
            {
                failed = ExceptionDispatchInfo.Capture(e);
            }
            catch (Exception e) when (e is not ProcessExit)
            {
                UnseenFailed($"After a transaction committed, this also failed: {e.Message}");
            }
        }

        failed?.Throw();
    }

    internal static EvalException ValidatorWrote() => Wrong("dosync: a validator cannot change a tref", default,
        "A validator that writes", "what a validator writes would not be validated",
        "Have the validator only return true or false, and make the change in the dosync.");

    internal static EvalException CommuteUsedTref() => Wrong("commute!: its function cannot read or change a tref", default,
        "A tref used in a commute", "this function may only use what it is given",
        "Pass what else it needs as an argument, as in (commute! log conj @user), and change other trefs in the dosync.");

    // Gives the value as the tref is to hold it, which is converted as its type asks.
    private SExprBase ChangeInTransaction(string name, TRefCell cell, SExprBase value, int argument, SourcePosition at)
    {
        RequireTransactional(name, value, at);
        var transaction = CurrentTransaction(name, at);
        var held = Written(name, "TRef", transaction.KeptOf(cell), value, argument, at);
        transaction.Write(cell, held);
        return held;
    }

    private static Transaction RequireTransaction(string message, SourcePosition at, string hint) =>
        Transaction.Current ?? throw Wrong(message, at, "Not in a transaction", "this is not inside dosync", hint);

    private static Transaction CurrentTransaction(string name, SourcePosition at) =>
        Transaction.Current ?? throw Wrong($"{name}: a tref can only be changed inside dosync", at,
            "Changed outside a transaction", "this tref is changed with no transaction",
            $"Put the change in dosync, as in (dosync ({name} ...)).");

    // A retry drops what a transaction wrote, but cannot take back a change to a dictionary or set.
    private static void RequireTransactional(string name, SExprBase value, SourcePosition at)
    {
        if (value is DotNetObject { Value: { } held } && MessageCopy.IsCollection(held))
            throw Wrong($"{name}: a tref cannot hold a mutable dictionary or set", at, "A mutable value in a tref",
                "a retry could not undo a change to this",
                "Use an immutable map or set, as in {:ann 1} or #{:ann}.");
    }

    // A built-in with an effect that a transaction run again would repeat, and that is not held until the commit.
    private void DefineEffect(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body, Parameter[] signature, string doc) =>
        DefineBuiltin(name, (args, at) =>
        {
            RefuseInTransaction(name, at);
            return body(args);
        }, signature, doc);

    private void DefineTransactionChecks()
    {
        // For a function of the core library that starts something async, so that the error names what was called.
        DefineBuiltin("%outside-transaction", (args, at) =>
        {
            RefuseInTransaction(((StringValue)args[0]).Value);
            return NilValue.Instance;
        });
        DefineBuiltin("%outside-transaction-wait", (args, at) =>
        {
            RefuseWaitInTransaction(((StringValue)args[0]).Value);
            return NilValue.Instance;
        });
    }

    // For what a transaction that is run again would do again.
    internal static void RefuseInTransaction(string name, SourcePosition at = default)
    {
        if (Transaction.Current is not null)
            throw Wrong($"{name}: not allowed inside dosync, which may run its body more than once", at,
                "Not allowed in a transaction", "a retry would do this again",
                "Do it after the dosync, or inside (after-commit ...).");
    }

    // For what waits. A transaction that waited would be overtaken by others while it did.
    internal static void RefuseWaitInTransaction(string name, SourcePosition at = default)
    {
        if (Transaction.Current is not null)
            throw Wrong($"{name}: a transaction cannot wait", at, "Waiting in a transaction",
                "this would wait inside dosync", "Wait before the dosync or after it, and keep the body to reading and changing trefs.");
    }
}
