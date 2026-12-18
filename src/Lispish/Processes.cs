using System.Collections.Concurrent;

namespace Lispish;

/// <summary>A process, as a program sees it: something to send messages to. Pids are equal if they are the same process.</summary>
public sealed record PidValue(long Id) : AtomBase
{
    // What a pid is the address of. A pid that is kept keeps its process's reason for ending, and no more.
    internal LispishProcess? Target { get; set; }

    public bool Equals(PidValue? other) => other is not null && Id == other.Id;

    public override int GetHashCode() => Id.GetHashCode();

    public override string ToString() => ToSyntax(); // .NET methods format what they are given with this

    public override string ToSyntax() => $"#<pid {Id}>";
}

/// <summary>What waiting for a message gives when none that was wanted arrived in time. A program never sees it.</summary>
internal sealed record ReceiveTimeout : AtomBase
{
    public static readonly ReceiveTimeout Instance = new();

    private ReceiveTimeout()
    {
    }

    public override string ToSyntax() => "#<receive-timeout>";
}

/// <summary>
/// Runs every process on one thread of its own, so that processes never run at the same time, and what they share needs
/// no locks. The thread is started when there is something to run and ends when nothing is, unless a process is alive,
/// as it may be waiting for a message.
/// </summary>
internal sealed class ProcessScheduler(Func<bool> anyAlive) : TaskScheduler
{
    private readonly object _gate = new();
    private readonly Queue<Task> _queue = new();
    private Thread? _thread;
    private bool _stopped;

    /// <summary>Runs the work on the scheduler's thread, after what is queued already.</summary>
    public void Post(Action work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, this);

    /// <summary>Runs no more, and lets the thread end. What is queued is dropped.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
            _queue.Clear();
            Monitor.PulseAll(_gate);
        }
    }

    protected override void QueueTask(Task task)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (OperatingSystem.IsBrowser())
            {
                // The browser has one thread and cannot start another, so what is queued runs there, one at a time, when
                // the code that is running waits, as the thread pool does in the browser.
                ThreadPool.UnsafeQueueUserWorkItem(_ => TryExecuteTask(task), null);
                return;
            }

            _queue.Enqueue(task);
            if (_thread is null)
            {
                // The stack is large because Lispish's calls nest on it, as they do on the main thread.
                _thread = new Thread(Run, maxStackSize: 256 * 1024 * 1024) { IsBackground = true, Name = "lispish processes" };
                _thread.Start();
            }
            else
            {
                Monitor.Pulse(_gate);
            }
        }
    }

    // Always queued, even from the thread that runs the queue, so that a process that sends a message does not run the
    // one that receives it before it carries on.
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

    protected override IEnumerable<Task> GetScheduledTasks()
    {
        lock (_gate) return [.. _queue];
    }

    private void Run()
    {
        while (true)
        {
            Task task;
            lock (_gate)
            {
                while (_queue.Count == 0)
                {
                    if (_stopped || !anyAlive())
                    {
                        _thread = null;
                        return;
                    }

                    Monitor.Wait(_gate, 100);
                }

                task = _queue.Dequeue();
            }

            TryExecuteTask(task);
        }
    }
}

/// <summary>
/// What has been sent to a process and not taken yet. Anything may send; only the process that owns it, which runs on the
/// scheduler's thread, takes. A message that a receive passes over is held, in order, for the next one to look at first.
/// </summary>
internal sealed class Mailbox(Evaluator evaluator, ProcessScheduler scheduler)
{
    private readonly object _gate = new();
    private Queue<SExprBase>? _arrived; // under the lock
    private bool _waiting, _wakeQueued; // under the lock
    private int _waits; // which wait a timeout is for; under the lock
    private bool _closed; // under the lock

    /// <summary>The process that this is the mailbox of, which what looks at its messages is run as.</summary>
    public LispishProcess? Owner { get; set; }

    // Only on the scheduler's thread.
    private List<SExprBase>? _held;
    private TaskCompletionSource<SExprBase>? _pending;
    private SExprBase? _wanted;
    private Timer? _timer;

    /// <summary>Adds a message, from any thread.</summary>
    public void Post(SExprBase message)
    {
        bool wake;
        lock (_gate)
        {
            if (_closed) return;
            (_arrived ??= new()).Enqueue(message);
            wake = _waiting && !_wakeQueued;
            _wakeQueued |= wake;
        }

        if (wake) scheduler.Post(WakeUp);
    }

    /// <summary>
    /// Takes the first message, in the order they arrived, that <paramref name="wanted"/> accepts, or waits for one. It
    /// is the message when there is one, and <see cref="ReceiveTimeout"/> when none came in <paramref name="timeout"/>
    /// milliseconds, where nil is not to wait for longer than there is a message for, and 0 is not to wait at all.
    /// </summary>
    public Task<SExprBase> Receive(SExprBase wanted, long? timeout)
    {
        if (Take(wanted) is { } message) return Task.FromResult(message);
        if (timeout == 0) return Task.FromResult<SExprBase>(ReceiveTimeout.Instance);

        var pending = new TaskCompletionSource<SExprBase>(TaskCreationOptions.RunContinuationsAsynchronously);
        int wait;
        lock (_gate)
        {
            // Something may have arrived while the messages were being looked at.
            if (_arrived is { Count: > 0 })
            {
                wait = -1;
            }
            else
            {
                wait = ++_waits;
                _waiting = true;
                _pending = pending;
                _wanted = wanted;
            }
        }

        if (wait < 0) return Receive(wanted, timeout);
        if (timeout is { } milliseconds)
            _timer = new Timer(_ => scheduler.Post(() => TimedOut(wait)), null, milliseconds, Timeout.Infinite);
        return pending.Task;
    }

    private void WakeUp()
    {
        ProcessSystem.RunAs(Owner);
        lock (_gate) _wakeQueued = false;
        if (_pending is not { } pending) return;
        try
        {
            if (Take(_wanted!, heldTested: true) is { } message) Finish(pending, message);
        }
        catch (Exception error)
        {
            // A guard that threw is the error of the receive, not of the scheduler.
            Finish(pending, null, error);
        }
    }

    private void TimedOut(int wait)
    {
        ProcessSystem.RunAs(Owner);
        lock (_gate)
        {
            if (wait != _waits || !_waiting) return;
        }

        if (_pending is { } pending) Finish(pending, ReceiveTimeout.Instance);
    }

    // Ends the wait, with a message or with the error that testing one raised.
    private void Finish(TaskCompletionSource<SExprBase> pending, SExprBase? message, Exception? error = null)
    {
        lock (_gate)
        {
            _waiting = false;
            _waits++;
        }

        _pending = null;
        _wanted = null;
        _timer?.Dispose();
        _timer = null;
        if (error is not null) pending.SetException(error);
        else pending.SetResult(message!);
    }

    /// <summary>Gives up waiting, for a process that is ending.</summary>
    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _waiting = false;
            _waits++;
            _arrived = null;
        }

        _held = null;
        _timer?.Dispose();
        _timer = null;
        _pending?.TrySetCanceled();
        _pending = null;
    }

    // The first held or arrived message that is wanted, taken out. A message that is looked at and is not wanted is held.
    // What is given is what the function wanted gave for it, which is run once for each message that is looked at. The
    // held messages were looked at by the wait that is going on, so when it is woken they are not looked at again.
    private SExprBase? Take(SExprBase wanted, bool heldTested = false)
    {
        var held = _held ??= [];
        for (var i = 0; i < held.Count && !heldTested; i++)
        {
            if (Accepts(wanted, held[i]) is not { } taken) continue;
            held.RemoveAt(i);
            return taken;
        }

        while (true)
        {
            SExprBase[] arrived;
            lock (_gate)
            {
                if (_arrived is not { Count: > 0 }) return null;
                arrived = [.. _arrived];
                _arrived.Clear();
            }

            // They are held before they are looked at, so that none is lost if what looks at one throws.
            var first = held.Count;
            held.AddRange(arrived);
            for (var i = first; i < held.Count; i++)
            {
                if (Accepts(wanted, held[i]) is not { } taken) continue;
                held.RemoveAt(i);
                return taken;
            }
        }
    }

    private SExprBase? Accepts(SExprBase wanted, SExprBase message) =>
        evaluator.Call(wanted, message) is var taken && Evaluator.IsTruthy(taken) ? taken : null;
}

/// <summary>A process: a function running on the scheduler, with a mailbox of its own.</summary>
internal sealed class LispishProcess(PidValue pid, Mailbox mailbox)
{
    private TaskCompletionSource<SExprBase>? _exited;
    private SExprBase? _reason;

    /// <summary>How many reductions a process has before the others have a turn, as OTP's CONTEXT_REDS.</summary>
    public const int Turn = 4000;

    private int _reductions;

    /// <summary>Counts a reduction. It is true once the turn is used up, and the next turn is counted from here.</summary>
    public bool Reduce()
    {
        if (++_reductions < Turn) return false;
        _reductions = 0;
        return true;
    }

    public PidValue Pid { get; } = pid;

    public Mailbox Mailbox { get; } = mailbox;

    /// <summary>Why the process ended, or null while it is running.</summary>
    public SExprBase? Reason => Volatile.Read(ref _reason);

    public Task<SExprBase> Exited
    {
        get
        {
            lock (this)
            {
                _exited ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                if (_reason is not null) _exited.TrySetResult(_reason);
                return _exited.Task;
            }
        }
    }

    public void End(SExprBase reason)
    {
        lock (this)
        {
            if (_reason is not null) return;
            Volatile.Write(ref _reason, reason);
            _exited?.TrySetResult(reason);
        }

        Mailbox.Close();
    }
}

/// <summary>The processes of one evaluator, and the thread that runs them.</summary>
internal sealed class ProcessSystem
{
    // The process whose code is running, wherever it has got to: it follows the code across a wait.
    private static readonly AsyncLocal<LispishProcess?> Running = new();

    private readonly Evaluator _evaluator;
    private ProcessScheduler _scheduler;
    private readonly ConcurrentDictionary<long, LispishProcess> _processes = new();
    private long _lastId;

    public ProcessSystem(Evaluator evaluator)
    {
        _evaluator = evaluator;
        _scheduler = new ProcessScheduler(() => !_processes.IsEmpty);
    }

    /// <summary>The process that the code running is part of, or null if it is not part of one.</summary>
    public static LispishProcess? Current => Running.Value;

    /// <summary>Makes the code that runs next, on this thread, part of the process.</summary>
    public static void RunAs(LispishProcess? process) => Running.Value = process;

    /// <summary>Starts a process that calls the function. It does not run before this returns.</summary>
    public PidValue Spawn(SExprBase function, SExprBase[] arguments)
    {
        var pid = new PidValue(Interlocked.Increment(ref _lastId));
        var process = new LispishProcess(pid, new Mailbox(_evaluator, _scheduler));
        pid.Target = process;
        process.Mailbox.Owner = process;
        _processes[pid.Id] = process;
        Task.Factory.StartNew(() => Run(process, function, arguments), CancellationToken.None,
            TaskCreationOptions.DenyChildAttach, _scheduler);
        return pid;
    }

    // What the process does, from its first call to its end. Whatever ends it, the process is gone afterwards.
    private async Task Run(LispishProcess process, SExprBase function, SExprBase[] arguments)
    {
        Running.Value = process;
        SExprBase reason = new KeywordValue("normal");
        try
        {
            var result = _evaluator.Call(function, arguments);
            if (Evaluator.TaskOf(result) is { } task) await task;
        }
        catch (Exception error)
        {
            reason = new List([new KeywordValue("error"), new StringValue(error.Message)]);
            _evaluator.ReportCrash(process.Pid, error);
        }
        finally
        {
            _processes.TryRemove(process.Pid.Id, out _);
            process.End(reason);
        }
    }

    /// <summary>Ends every process and the thread, for a program that is finished with them.</summary>
    public void Stop()
    {
        foreach (var process in _processes.Values.ToArray()) process.End(new KeywordValue("killed"));
        _processes.Clear();
        _scheduler.Stop();
        _scheduler = new ProcessScheduler(() => !_processes.IsEmpty);
    }
}

/// <summary>
/// What is sent to a process is a copy of it where it can be changed, so that two processes never share something that
/// one of them may change. A dict or a hash-set is copied, with those inside it, and so is a list, a vector or a record
/// that holds one. Anything that cannot be changed is passed on as it is, which costs a look at what a list holds. Any
/// other .NET object is passed on as it is, so what it is for is up to the program.
/// </summary>
internal static class MessageCopy
{
    public static SExprBase Of(SExprBase message) => message switch
    {
        DotNetObject { Value: { } value } when IsCollection(value) => new DotNetObject(Copy(value)),
        List { IsEmpty: false } list => Items(list, out var items) ? new List(items) : list,
        VectorValue vector => Items(vector.Items, out var items) ? new VectorValue([.. items]) : vector,
        RecordValue record => Items(record.Values, out var items)
            ? new RecordValue(record.Type, [.. items]) : record,
        _ => message
    };

    // Whether anything in the items was copied, and if so the items, which are the copies.
    private static bool Items(IEnumerable<SExprBase> original, out SExprBase[] items)
    {
        items = [.. original];
        var changed = false;
        for (var i = 0; i < items.Length; i++)
        {
            var copy = Of(items[i]);
            if (ReferenceEquals(copy, items[i])) continue;
            items[i] = copy;
            changed = true;
        }

        return changed;
    }

    private static bool IsCollection(object value) =>
        value is System.Collections.IDictionary
        || value.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(HashSet<>);

    private static object? CopyOf(object? item) => item switch
    {
        SExprBase lisp => Of(lisp),
        { } other when IsCollection(other) => Copy(other),
        _ => item
    };

    private static object Copy(object value)
    {
        var type = value.GetType();
        var comparer = type.GetProperty("Comparer")?.GetValue(value);
        var copy = comparer is null ? Activator.CreateInstance(type)! : Activator.CreateInstance(type, comparer)!;
        if (value is System.Collections.IDictionary dictionary)
        {
            var target = (System.Collections.IDictionary)copy;
            foreach (System.Collections.DictionaryEntry entry in dictionary) target[entry.Key] = CopyOf(entry.Value);
            return copy;
        }

        var add = type.GetMethod(nameof(HashSet<int>.Add))!;
        foreach (var item in (System.Collections.IEnumerable)value) add.Invoke(copy, [CopyOf(item)]);
        return copy;
    }
}
