using System.Runtime.CompilerServices;

namespace Lispish;

// A flow, and a task that go, ch/each or ch/sink gives, runs on its own, so one that fails while nothing waits for it or
// looks at it would say nothing at all. It is reported then: after a little while, in which a program that is about to
// wait for it can, or when the program ends.
public sealed partial class Evaluator
{
    // How long a failure waits to be looked at before it is reported.
    internal TimeSpan TimeToLook { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// What is told of a flow, or of a task of go, ch/each or ch/sink, that failed and that nothing has waited for or
    /// looked at. It is written to standard error unless this is set.
    /// </summary>
    public Action<string> UnseenFailed { get; set; } = Console.Error.WriteLine;

    // Told of the error itself and the names of the flow and node, instead of the above, where errors are written as data.
    internal Action<Exception, string, string>? UnseenFlowError { get; set; }

    // The same for a task: what it says, and what gave it.
    internal Action<Exception, Diagnostic, string>? UnseenTaskError { get; set; }

    // Told of what is about to be said of a task, however it is then written. The error cases judge it.
    internal Action<Exception, Diagnostic>? TellingOfTask { get; set; }

    private readonly System.Collections.Generic.List<UnseenFailure> _unseen = [];

    // The watched tasks that are still running.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Task, bool> _running = new();

    /// <summary>
    /// Waits until the go blocks have finished and each process has ended or is waiting for a message, so that what fails
    /// in them has been told of. Only time in which there were threads to run them counts against the limit, as a busy
    /// machine can keep a block waiting for its turn. It gives up after fifteen times the limit however busy it is.
    /// </summary>
    internal void Settle(TimeSpan limit)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var turn = TimeSpan.FromMilliseconds(50);
        for (var had = TimeSpan.Zero; Pending() && had < limit; had += turn)
        {
            // Done only once the pool has run a timer and what waits for it, which is what a go block needs of it.
            var given = Task.Run(() => Task.Delay(turn));
            while (!given.Wait(5))
                if (!Pending() || clock.Elapsed >= limit * 15) return;
        }

        // A task stays listed until what failed in it has been noted, which is after it has completed.
        bool Pending() => !_running.IsEmpty || Volatile.Read(ref _busyAgents) > 0 || _processes is { IsBusy: true };
    }

    private sealed class UnseenFailure(Func<bool> seen, Action tell)
    {
        public Func<bool> Seen { get; } = seen;
        public Action Tell { get; } = tell;
        public Timer? Timer { get; set; }
    }

    /// <summary>Reports now, for a program that is ending, what would have been reported shortly.</summary>
    public void ReportUnseenFailures()
    {
        UnseenFailure[] waiting;
        lock (_unseen) waiting = [.. _unseen];
        foreach (var failure in waiting) Report(failure);
    }

    private void Report(UnseenFailure failure)
    {
        lock (_unseen)
            if (!_unseen.Remove(failure)) return;
        failure.Timer?.Dispose();
        if (_disposed || failure.Seen()) return;
        try
        {
            failure.Tell();
        }
        catch (Exception)
        {
            // This may be on a timer's thread, where an error would end the process.
        }
    }

    private void DropUnseenFailures()
    {
        lock (_unseen)
        {
            foreach (var failure in _unseen) failure.Timer?.Dispose();
            _unseen.Clear();
        }
    }

    private void Unseen(Func<bool> seen, Action tell)
    {
        var failure = new UnseenFailure(seen, tell);
        lock (_unseen)
        {
            _unseen.Add(failure);
            failure.Timer = new Timer(_ => Report(failure), null, TimeToLook, Timeout.InfiniteTimeSpan);
        }
    }

    private void DefineUnseenFailures()
    {
        // (%flow-failed! seen flow node item error location)
        DefineBuiltin("%flow-failed!", args =>
        {
            if (args is not [AtomCell seen, var flow, var node, var item, DotNetObject { Value: Exception error }, var at])
                return NilValue.Instance;
            Unseen(() => IsTruthy(seen.Value), () =>
            {
                if (UnseenFlowError is { } data) data(error, Name(flow), Name(node));
                else UnseenFailed(Said(flow, node, item, error, at as StringValue));
            });
            return NilValue.Instance;
        });

        // (%watch what task) gives the task, which is reported if it fails and nothing looks at it. What is "go",
        // "dosync-async", "ch/each" or "ch/sink"; the first two are written where they start, and the others are
        // functions that were called there.
        _core.Define("%watch", new BuiltinFunction("%watch", (args, at) =>
        {
            var what = ((StringValue)args[0]).Value;
            // Not through TaskOf, which is looking at it.
            if (args[1] is DotNetObject { Value: Task task }) Watch(task, what, what is "go" or "dosync-async" ? at : t_caller);
            return args[1];
        }) { KnowsCaller = true });
    }

    [ThreadStatic] private static SourcePosition t_caller;

    // Where the function whose body this scope is part of was called from.
    private static void NoteCaller(Environment env)
    {
        var scope = env;
        while (scope is { Closure: null }) scope = scope.Parent;
        t_caller = scope?.CalledAt ?? default;
    }

    private void Watch(Task task, string what, SourcePosition at)
    {
        // The libraries' own go blocks, and their own calls of ch/each and ch/sink, pass errors on in their own ways.
        if (task.IsCompletedSuccessfully || task.IsCanceled || EmbeddedSources.IsEmbedded(at.SourceId)) return;

        var seen = TaskSight.Watch(task);
        if (task.IsCompleted)
        {
            if (task.IsFaulted) Failed(task);
            return;
        }

        _running[task] = true;
        // Added before anything can await the task, so it runs first, and on the thread that failed where it can.
        task.ContinueWith(done =>
        {
            if (done.IsFaulted) Failed(done);
            _running.TryRemove(done, out _);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return;

        void Failed(Task failed)
        {
            var error = failed.Exception!.InnerException!;
            // A cancellation, and the end of a process, are not failures to tell of.
            if (seen.Value || _disposed || Ended(error)) return;
            Unseen(() => seen.Value, () => Tell(error, what, at));
        }
    }

    private static bool Ended(Exception error)
    {
        if (ProcessSystem.CannotBeCaught(error)) return true;
        for (var e = error; e is not null; e = e.InnerException!)
            if (e is OperationCanceledException) return true;
        return false;
    }

    private void Tell(Exception error, string what, SourcePosition at)
    {
        var thing = what == "go" ? "go block" : what;
        var said = error is EvalException own ? own.Diagnostic : new Diagnostic(error.Message.ReplaceLineEndings(" "));
        if (at.IsKnown) said = said with { Secondary = [.. said.Secondary, new Label(at, $"in the {thing} started here")] };
        var advice = what == "go"
            ? "To handle it, await the task go gives, or catch the error inside the block."
            : $"To handle it, await the task {what} gives, and catch the error there.";

        said = said with { Hint = said.Hint is null ? advice : $"{said.Hint} {advice}" };
        TellingOfTask?.Invoke(error, said);
        if (UnseenTaskError is { } data)
            data(error, said, what);
        else
            UnseenFailed($"A {(what == "go" ? "go block" : what + " task")} failed and nothing was waiting for it:\n"
                         + DiagnosticRenderer.Render(said));
    }

    private static string Name(SExprBase x) => x is StringValue text ? text.Value : x.ToSyntax();

    private static string Said(SExprBase flow, SExprBase node, SExprBase item, Exception error, StringValue? at)
    {
        var of = item is NilValue ? "" : $", with the item {Blame.Shown(item)},";
        // An error of Lispish's own says where it was; one that .NET threw is shown with where the node is written.
        var why = error is EvalException
            ? DiagnosticRenderer.Render(error)
            : DiagnosticRenderer.Render(new Diagnostic(error.Message.ReplaceLineEndings(" "))
            {
                Hint = at is null ? null : $"The node is at {at.Value}."
            });
        return $"Flow {Name(flow)} failed at node {Name(node)}{of} and nothing was waiting for it:\n{why}\n\n"
               + "To handle it, wait for the flow with flow/result, or give the node :on-error.";
    }
}

// Which of the tasks that are watched something has looked at: awaited, read a member of, or given to .NET.
internal static class TaskSight
{
    private static readonly ConditionalWeakTable<Task, StrongBox<bool>> Watched = new();

    // Set while Lispish itself asks what a value is, as to show one that was typed, which is not the program looking.
    [ThreadStatic] private static bool t_glancing;

    public static T Glance<T>(Func<T> ask)
    {
        var outer = t_glancing;
        t_glancing = true;
        try
        {
            return ask();
        }
        finally
        {
            t_glancing = outer;
        }
    }

    public static StrongBox<bool> Watch(Task task) => Watched.GetValue(task, static _ => new StrongBox<bool>());

    public static object? Look(object? value)
    {
        if (value is Task task && !t_glancing && Watched.TryGetValue(task, out var seen)) seen.Value = true;
        return value;
    }
}
