using System.Runtime.ExceptionServices;

namespace Lispish;

public sealed partial class Evaluator
{
    // As many as Clojure allows. Only something that commits to the same trefs on every attempt reaches it.
    private const int TransactionAttempts = 10_000;

    private void DefineTransactions()
    {
        DefineTransactionChecks();
        DefineBuiltin("tref", (args, at) =>
        {
            if (args.Count == 0) throw EvalException.Misused("tref takes a value, then options");
            RequireTransactional("tref", args[0], at);
            var cell = new TRefCell(args[0]);
            SetValidatorOption("tref", args, cell.Watching, cell.Value, at);
            return cell;
        },
            signature: "value &key validator meta", doc: "Makes a tref, a value that dosync changes, so that several can be changed together or not at all. The value should be immutable. A validator is asked before each commit.");
        DefineBuiltin("tref?", args => Boolean(One("tref?", args) is TRefCell),
            signature: "x", doc: "True if x is a tref.");
        DefineBuiltin("retry", (args, at) =>
        {
            if (args.Count != 0) throw EvalException.Misused("retry takes no arguments");
            var transaction = Transaction.Current ?? throw Wrong("retry: there is no transaction to run again", at,
                "Not in a transaction", "this is not inside dosync",
                "Call retry inside dosync, after reading the tref that it should wait for.");
            if (transaction.Validating)
                throw Wrong("retry: a validator cannot wait", at, "A validator that retries",
                    "a validator only says yes or no", "Check the value in the dosync, and call retry there.");
            transaction.Retry(at);
            return NilValue.Instance;
        },
            signature: "", doc: "Gives up this attempt at the transaction, and runs it again once a tref it has read changes. Use it in dosync when the values read will not do yet.");
        DefineBuiltin("%attempt-dosync", (args, at) =>
        {
            var body = args[0];
            var (result, changed) = Attempt(() => Invoke(body, [], at), at);
            return changed is null ? result : new DotNetObject(new MustRetry(changed.Task));
        });
        DefineBuiltin("%waiting", args =>
            args[0] is DotNetObject { Value: MustRetry retry } ? new DotNetObject(retry.Changed) : NilValue.Instance);
        DefineBuiltin("%or-else", (args, at) =>
        {
            var transaction = Transaction.Current ?? throw Wrong("or-else: there is no transaction to run it in", at,
                "Not in a transaction", "this is not inside dosync",
                "Put it inside dosync, as in (dosync (or-else (take-one a) (take-one b))).");
            for (var i = 0; i < args.Count - 1; i++)
                if (transaction.TryBranch(() => Invoke(args[i], [], at), out var taken))
                    return taken;
            // The last branch's retry is the whole transaction's.
            return Invoke(args[^1], [], at);
        });
        DefineBuiltin("%after-commit", (args, at) =>
        {
            var transaction = Transaction.Current ?? throw Wrong("after-commit: there is no transaction to wait for", at,
                "Not in a transaction", "this is not inside dosync",
                "Write after-commit inside dosync, or leave it out to run the code now.");
            var function = args[0];
            transaction.AfterCommit.Add(() => Invoke(function, [], at));
            return NilValue.Instance;
        });
    }

    // What an attempt of dosync-async gives in place of a result when it called retry.
    private sealed record MustRetry(Task Changed);

    // Runs the body of a dosync, or joins the transaction that is already running.
    internal SExprBase Transact(Func<SExprBase> body, SourcePosition at)
    {
        if (Transaction.Current is not null) return body();

        while (true)
        {
            var (result, changed) = Attempt(body, at);
            if (changed is null) return result;
            BlockUntil(changed, at);
        }
    }

    // Commits the body's transaction and does what was waiting for that. If it called retry, there is no result, and
    // changed completes once it is worth running again.
    private (SExprBase Result, TaskCompletionSource? Changed) Attempt(Func<SExprBase> body, SourcePosition at)
    {
        var outcome = Transaction.Run(body,
            attempt =>
            {
                attempt.Validating = true;
                foreach (var (cell, value) in attempt.Writes)
                    Validate("dosync", cell.Watching, value, at);
            },
            TransactionAttempts,
            () => Wrong($"dosync: gave up after {TransactionAttempts} attempts, as other code kept changing what it read", at,
                "The transaction could not commit", "every attempt at this was overtaken",
                "Make the body shorter, or look for code in it that waits for another transaction on the same trefs."),
            retriedAt => Wrong("retry: nothing was read, so no change could wake it", retriedAt,
                "A retry that would wait forever", "no tref was read before this",
                "Read a tref with @ first, and call retry when its value will not do."));
        if (outcome.Changed is not null) return (NilValue.Instance, outcome.Changed);

        RunAll([
            .. outcome.Transaction.Sends,
            .. outcome.Changes.Select(change => (Action)(() => Notify(change.Cell, change.Cell.Watching, change.Old, change.New, at))),
            .. outcome.Transaction.AfterCommit
        ]);
        return (outcome.Result, null);
    }

    private static void BlockUntil(TaskCompletionSource changed, SourcePosition at)
    {
        using var withdraw = new CancellationTokenSource();
        try
        {
            BlockOn(withdraw, async token =>
            {
                await changed.Task.WaitAsync(token);
                return true;
            }).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (withdraw.IsCancellationRequested)
        {
            throw Wrong("dosync: cannot block here, and this retry has to wait for a tref to change", at,
                "Cannot block here", "this would block until another transaction commits",
                "Use (await (dosync-async ...)), which waits without blocking.");
        }
        finally
        {
            // Takes it off the trefs, if it was not a commit that ended the wait.
            changed.TrySetCanceled();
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

    private void ChangeInTransaction(string name, TRefCell cell, SExprBase value, SourcePosition at)
    {
        RequireTransactional(name, value, at);
        CurrentTransaction(name, at).Write(cell, value);
    }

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
    private void DefineEffect(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body, string signature, string doc) =>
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
