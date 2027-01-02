using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace Lispish;

/// <summary>A process, as a program sees it: something to send messages to. Pids are equal if they are the same process.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record PidValue(long Id) : AtomBase
{
    internal override string KindName => "Process";

    // What a pid is the address of. A pid that is kept keeps its process's reason for ending, and no more.
    internal LispishProcess? Target { get; set; }

    // The defserver that the process runs, or null.
    internal ServerDefinition? Server { get; set; }

    public bool Equals(PidValue? other) => other is not null && Id == other.Id;

    public override int GetHashCode() => Id.GetHashCode();

    public override string ToSyntax() => $"#<pid {Id}>";
}

/// <summary>What a monitor is known by. Refs are equal if they are the same monitor.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record RefValue(long Id) : AtomBase
{
    internal override string KindName => "Ref";


    public override string ToSyntax() => $"#<ref {Id}>";
}

/// <summary>Thrown in a process that is to end, with the reason, which is not an error of the program.</summary>
internal sealed class ProcessExit(SExprBase reason) : Exception("the process was ended")
{
    public SExprBase Reason { get; } = reason;
}

/// <summary>
/// Thrown when code that was given a limit on the steps it may take has taken them all, as a program that never ends does.
/// A program cannot catch it, though it can clean up after it.
/// </summary>
public sealed class StepLimitExceeded() : Exception("the code took more steps than it was allowed")
{
    /// <summary>Whether the error is this, or was caused by it, as when a call that failed adds to it.</summary>
    public static bool IsIn(Exception error)
    {
        for (var e = error; e is not null; e = e.InnerException)
            if (e is StepLimitExceeded) return true;
        return false;
    }
}

/// <summary>What waiting for a message gives when none that was wanted arrived in time. A program never sees it.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record ReceiveTimeout : AtomBase
{
    internal override string KindName => "value";

    public static readonly ReceiveTimeout Instance = new();

    private ReceiveTimeout()
    {
    }

    public override string ToSyntax() => "#<receive-timeout>";
}

/// <summary>
/// Runs the processes given to it on one thread at a time, so that what belongs to one of them needs no locks. There is one
/// of these per thread asked for, so processes on different ones run at the same time. The thread is started when there is
/// something to run and ends when nothing is, unless a process is alive, as it may be waiting for a message. When the code
/// on it has to block, another thread takes over until it can carry on (see <see cref="Block"/>).
/// </summary>
internal sealed class ProcessScheduler(Func<bool> anyAlive) : TaskScheduler
{
    private readonly object _gate = new();
    // What is to be done, in turn: a task to run, or a Resumer to hand over to.
    private readonly Queue<object> _queue = new();
    [ThreadStatic] private static ProcessScheduler? t_current;

    // The one thread that may run the processes now, or null if there is none.
    private Thread? _thread;
    private bool _stopped;

    // A thread that was blocked, waiting for its turn to carry on.
    private sealed class Resumer(Thread thread)
    {
        public Thread Thread => thread;
        public bool Ready;
    }

    /// <summary>Whether the code running is on this scheduler's thread, where what belongs to its processes may be changed.</summary>
    public bool IsCurrent => OperatingSystem.IsBrowser() || t_current == this;

    /// <summary>Runs the work on the scheduler's thread, after what is queued already.</summary>
    public void Post(Action work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, this);

    /// <summary>Runs no more, and lets the thread end. What is queued is dropped.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
            // Those that wait to carry on are let go, to find that their processes have ended.
            foreach (var resumer in _queue.OfType<Resumer>()) resumer.Ready = true;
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
            if (_thread is null) StartThread();
            else Monitor.PulseAll(_gate);
        }
    }

    // Under the lock. What the thread that starts it was doing does not flow to it.
    private void StartThread()
    {
        // The stack is large because Lispish's calls nest on it, as they do on the main thread.
        _thread = new Thread(Run, maxStackSize: 256 * 1024 * 1024) { IsBackground = true, Name = "lispish processes" };
        _thread.UnsafeStart();
    }

    /// <summary>
    /// Waits, by blocking, without stopping the other processes. If this is the thread that runs them, another takes over
    /// while it waits, and this one then queues to have them back, so that only one of the two ever runs Lispish.
    /// </summary>
    public void Block(Action wait)
    {
        if (t_current != this)
        {
            wait();
            return;
        }

        t_current = null;
        lock (_gate)
        {
            if (!_stopped) StartThread();
        }

        try
        {
            wait();
        }
        finally
        {
            Resume();
            t_current = this;
        }
    }

    private void Resume()
    {
        var resumer = new Resumer(Thread.CurrentThread);
        lock (_gate)
        {
            if (_stopped) return;
            if (_thread is null)
            {
                _thread = resumer.Thread;
                return;
            }

            _queue.Enqueue(resumer);
            Monitor.PulseAll(_gate);
            while (!resumer.Ready) Monitor.Wait(_gate);
        }
    }

    // Always queued, even from the thread that runs the queue, so that a process that sends a message does not run the
    // one that receives it before it carries on.
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

    protected override IEnumerable<Task> GetScheduledTasks()
    {
        lock (_gate) return [.. _queue.OfType<Task>()];
    }

    private void Run()
    {
        t_current = this;
        while (true)
        {
            object next;
            lock (_gate)
            {
                while (_queue.Count == 0)
                {
                    if (_stopped || !anyAlive())
                    {
                        if (_thread == Thread.CurrentThread) _thread = null;
                        return;
                    }

                    Monitor.Wait(_gate, 100);
                }

                next = _queue.Dequeue();
                if (next is Resumer resumer)
                {
                    // This thread has stood in for that one, and is done.
                    _thread = resumer.Thread;
                    resumer.Ready = true;
                    Monitor.PulseAll(_gate);
                    return;
                }
            }

            TryExecuteTask((Task)next);
        }
    }
}

/// <summary>
/// The messages a receive has looked at, in order. One is mostly taken from near the front, when there is a backlog, or
/// near the back, when a reply is picked out from behind one, so whichever side of it has fewer is what moves up.
/// </summary>
internal sealed class HeldMessages
{
    private readonly List<SExprBase> _items = [];
    private int _start; // the places before this are empty

    public int Count => _items.Count - _start;

    public SExprBase this[int index] => _items[_start + index];

    public void AddRange(IEnumerable<SExprBase> messages) => _items.AddRange(messages);

    public List<SExprBase> ToList() => _items.GetRange(_start, Count);

    public void RemoveAll(Predicate<SExprBase> taken)
    {
        Compact();
        _items.RemoveAll(taken);
    }

    public void RemoveAt(int index)
    {
        if (index >= Count - index - 1)
        {
            _items.RemoveAt(_start + index);
            return;
        }

        var span = CollectionsMarshal.AsSpan(_items)[_start..];
        span[..index].CopyTo(span[1..]);
        span[0] = null!; // so that it can be collected
        _start++;
        // Dropping the empty places costs as much as there are messages, so it waits until there are as many of them.
        if (_start >= Count) Compact();
    }

    private void Compact()
    {
        _items.RemoveRange(0, _start);
        _start = 0;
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

    /// <summary>The scheduler of the process that this is the mailbox of, which is where its state is looked at.</summary>
    public ProcessScheduler Scheduler => scheduler;

    /// <summary>The process that this is the mailbox of, which what looks at its messages is run as.</summary>
    public LispishProcess? Owner { get; set; }

    // Only on the scheduler's thread.
    private HeldMessages? _held;
    private TaskCompletionSource<SExprBase>? _pending;
    private SExprBase? _wanted;
    private Timer? _timer;

    private Func<SExprBase, bool>[] _taps = []; // under the lock

    /// <summary>
    /// Adds a tap: a function that is shown each message as it is posted, from any thread, and says whether it took it,
    /// in which case the message is not put in the mailbox. A tap must not wait and must not run Lispish code. The
    /// messages that are in the mailbox already are shown to it first, in order. Only on the scheduler's thread.
    /// </summary>
    public void AddTap(Func<SExprBase, bool> tap)
    {
        SExprBase[] arrived = [];
        lock (_gate)
        {
            if (_closed) return;
            _taps = [.. _taps, tap];
            if (_arrived is { Count: > 0 })
            {
                arrived = [.. _arrived];
                _arrived.Clear();
            }
        }

        var held = _held ??= new();
        held.AddRange(arrived);
        held.RemoveAll(message => tap(message));
    }

    /// <summary>Adds a message, from any thread.</summary>
    public void Post(SExprBase message)
    {
        bool wake;
        lock (_gate)
        {
            if (_closed) return;
            foreach (var tap in _taps)
                if (tap(message)) return;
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

    /// <summary>The messages in the mailbox, in the order a receive would look at them. Only on the scheduler's thread.</summary>
    public List<SExprBase> Snapshot()
    {
        var messages = _held?.ToList() ?? [];
        lock (_gate)
        {
            if (_arrived is not null) messages.AddRange(_arrived);
        }

        return messages;
    }

    /// <summary>Ends the wait that is going on, if there is one, with the exit that is to end the process.</summary>
    public void Interrupt(ProcessExit exit)
    {
        lock (_gate)
        {
            if (!_waiting) return;
        }

        if (_pending is { } pending) Finish(pending, null, exit);
    }

    /// <summary>Whether a receive is waiting for a message.</summary>
    public bool IsWaiting
    {
        get
        {
            lock (_gate) return _waiting;
        }
    }

    /// <summary>How many messages there are, held or not yet looked at.</summary>
    public int Count
    {
        get
        {
            lock (_gate) return (_held?.Count ?? 0) + (_arrived?.Count ?? 0);
        }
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
            _taps = [];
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
        var held = _held ??= new();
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
                if (Accepts(wanted, held[i], quietly: heldTested) is not { } taken) continue;
                held.RemoveAt(i);
                return taken;
            }
        }
    }

    // A wait that is woken looks at the message on the scheduler's thread, where the debugger has no line of control for
    // the process, and at the line of the receive that is waiting. That is not the process running its own code.
    private SExprBase? Accepts(SExprBase wanted, SExprBase message, bool quietly = false)
    {
        var taken = quietly ? Debugger.Quietly(() => evaluator.Call(wanted, message)) : evaluator.Call(wanted, message);
        return Evaluator.IsTruthy(taken) ? taken : null;
    }
}

/// <summary>A process: a function running on the scheduler, with a mailbox of its own.</summary>
internal sealed class LispishProcess(PidValue pid, Mailbox mailbox)
{
    private TaskCompletionSource<SExprBase>? _exited;
    private SExprBase? _reason;

    /// <summary>How many reductions a process has before the others have a turn, as OTP's CONTEXT_REDS.</summary>
    public const int Turn = 4000;

    private int _reductions, _turns;

    /// <summary>The process that started this one, or null if the host did.</summary>
    public PidValue? Parent { get; init; }

    /// <summary>How many reductions the process has made, which is how many awaits.</summary>
    public long Reductions => (long)_turns * Turn + _reductions;

    /// <summary>Counts a reduction. It is true once the turn is used up, and the next turn is counted from here.</summary>
    public bool Reduce()
    {
        if (++_reductions < Turn) return false;
        _reductions = 0;
        _turns++;
        return true;
    }

    public PidValue Pid { get; } = pid;

    // Who is linked to this process and who watches it. Only the scheduler's thread looks at these, and most processes
    // have none, so they are made when there is one.
    /// <summary>The name the process was registered under, if it was.</summary>
    public string? Name { get; set; }

    /// <summary>The groups the process is in. Under the lock of the process system's groups.</summary>
    public HashSet<string>? Groups { get; set; }

    private Relations? _relations;
    private SExprBase? _doom;

    public sealed class Relations
    {
        public readonly HashSet<LispishProcess> Links = [];
        public readonly Dictionary<long, LispishProcess> Watchers = []; // monitors of this process, by ref
        public readonly Dictionary<long, LispishProcess> Watching = []; // monitors that this process made, by ref
        public bool Trapping;
    }

    public Relations Related => _relations ??= new();

    public Relations? RelatedIfAny => _relations;

    /// <summary>Why the process is to end, set by a signal, which the process gives way to where it next waits.</summary>
    public SExprBase? Doom => Volatile.Read(ref _doom);

    public void SetDoom(SExprBase reason) => Interlocked.CompareExchange(ref _doom, reason, null);

    /// <summary>Gives way to a signal that has ended the process.</summary>
    public void CheckDoom()
    {
        if (Doom is { } reason) throw new ProcessExit(reason);
    }

    public Mailbox Mailbox { get; } = mailbox;

    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>Cancelled when the process ends, for any reason, so that what it waits on in a channel is withdrawn.</summary>
    public CancellationToken Lifetime => _lifetime.Token;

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

    /// <summary>Ends the process, which is true if it was this that ended it.</summary>
    public bool End(SExprBase reason)
    {
        // Before whoever waits for the end is told, so that what it finds is a channel with nothing of the process on it.
        _lifetime.Cancel();
        lock (this)
        {
            if (_reason is not null) return false;
            Volatile.Write(ref _reason, reason);
            _exited?.TrySetResult(reason);
        }

        Mailbox.Close();
        return true;
    }
}

/// <summary>The processes of one evaluator, and the thread that runs them.</summary>
internal sealed class ProcessSystem
{
    // The process whose code is running, wherever it has got to: it follows the code across a wait.
    private static readonly AsyncLocal<LispishProcess?> Running = new();

    /// <summary>Makes what runs from here no process's code, though it flowed from one's.</summary>
    public static void Leave() => Running.Value = null;

    private readonly Evaluator _evaluator;
    private ProcessScheduler[] _schedulers;
    private readonly int _threads;
    private int _next;
    private readonly ConcurrentDictionary<long, LispishProcess> _processes = new();
    private readonly ConcurrentDictionary<string, LispishProcess> _names = new();
    private readonly Dictionary<string, List<LispishProcess>> _groups = new(); // under its own lock
    private long _lastId;

    public ProcessSystem(Evaluator evaluator, int threads)
    {
        _evaluator = evaluator;
        // The browser has the one thread that there is.
        _threads = OperatingSystem.IsBrowser() ? 1 : threads;
        _schedulers = NewSchedulers();
    }

    private ProcessScheduler[] NewSchedulers() =>
        [.. Enumerable.Range(0, _threads).Select(_ => new ProcessScheduler(() => !_processes.IsEmpty))];

    // A process is on one scheduler for as long as it lives, and is looked at and changed only by its thread.
    private ProcessScheduler NextScheduler() => _schedulers[(int)((uint)Interlocked.Increment(ref _next) % (uint)_threads)];

    // Does what changes a process where it is, at once if that is where this is, or else on its thread, after what runs.
    private static void RunOn(LispishProcess process, Action action)
    {
        var home = process.Mailbox.Scheduler;
        if (home.IsCurrent) action();
        else home.Post(action);
    }

    /// <summary>The process that the code running is part of, or null if it is not part of one.</summary>
    public static LispishProcess? Current => Running.Value;

    /// <summary>Makes the code that runs next, on this thread, part of the process.</summary>
    public static void RunAs(LispishProcess? process) => Running.Value = process;

    /// <summary>
    /// Starts a process that calls the function. It does not run before this returns. It may be linked to the one that
    /// starts it, and watched by it, from the first, so that nothing it does can be missed.
    /// </summary>
    public PidValue Spawn(
        SExprBase function, SExprBase[] arguments, bool link = false, RefValue? monitor = null,
        SourcePosition startedAt = default, List? call = null)
    {
        var scheduler = NextScheduler();
        // Set before the pid is given out, as it may be checked before the process has run.
        var pid = new PidValue(Interlocked.Increment(ref _lastId)) { Server = Evaluator.ServerOf(function) };
        var process = new LispishProcess(pid, new Mailbox(_evaluator, scheduler)) { Parent = Current?.Pid };
        pid.Target = process;
        process.Mailbox.Owner = process;
        if (Current is { } parent)
        {
            // Nothing runs the new process yet, so it can be changed from here, and the parent is the process running.
            if (link)
            {
                process.Related.Links.Add(parent);
                parent.Related.Links.Add(process);
            }

            if (monitor is not null)
            {
                process.Related.Watchers[monitor.Id] = parent;
                parent.Related.Watching[monitor.Id] = process;
            }
        }

        _processes[pid.Id] = process;
        Task.Factory.StartNew(() => Run(process, function, arguments, startedAt, call), CancellationToken.None,
            TaskCreationOptions.DenyChildAttach, scheduler);
        return pid;
    }

    /// <summary>A ref for a monitor that is made as a process is started.</summary>
    public RefValue NewRef() => new(Interlocked.Increment(ref _lastRef));

    // What the process does, from its first call to its end. Whatever ends it, the process is gone afterwards.
    private async Task Run(
        LispishProcess process, SExprBase function, SExprBase[] arguments, SourcePosition startedAt, List? call)
    {
        Running.Value = process;
        _evaluator.Debugger?.BeginProcess(process.Pid.Id);
        SExprBase reason = new KeywordValue("normal");
        try
        {
            // With the call that was written, what the function says of an argument is shown there.
            var result = call is null
                ? _evaluator.Call(function, arguments)
                : _evaluator.CallFromDotNet(function, arguments, startedAt, call);
            // A task that is the result is part of the work: the process lasts as long as it does, and what it throws is
            // the process's crash. That goes on for a task that gives a task, as an async function that returns one does.
            while (Evaluator.TaskOf(result) is { } task)
            {
                await task;
                result = Evaluator.ResultOf(task);
            }
        }
        catch (Exception thrown)
        {
            var error = thrown;
            if (ExitOf(error) is { } exit)
            {
                reason = exit.Reason;
            }
            else if ((process.Reason ?? process.Doom) is { } ended)
            {
                // Ended already, by a signal or by StopProcesses, and what is thrown now is only what that left behind (a wait
                // withdrawn as the process ended may throw before the reason is set, so the signal's is looked at too).
                reason = ended;
            }
            else
            {
                // Raised by library code that the process was started in, with no call of the program's to show.
                if (error is EvalException { Position.IsKnown: false } unplaced && startedAt.IsKnown)
                    error = unplaced.At(startedAt);
                reason = new List([new KeywordValue("error"), new StringValue(error.Message)]);
                _evaluator.ReportCrash(process.Pid, error);
            }
        }
        finally
        {
            // A signal that came as the process was finishing is the reason it ended, as if it had been seen at once.
            if (process.Doom is { } doom && reason is KeywordValue { Name: "normal" }) reason = doom;
            _processes.TryRemove(process.Pid.Id, out _);
            _evaluator.Debugger?.EndProcess(process.Pid.Id);
            ReleaseName(process);
            if (process.End(reason)) Ended(process, reason);
        }
    }

    // An exit may come wrapped in what a call that failed adds to it.
    internal static ProcessExit? ExitOf(Exception error)
    {
        for (var e = error; e is not null; e = e.InnerException)
            if (e is ProcessExit exit) return exit;
        return null;
    }

    /// <summary>Whether what was thrown is not an error for a program to handle: the end of a process, or the end of its steps.</summary>
    internal static bool CannotBeCaught(Exception error)
    {
        for (var e = error; e is not null; e = e.InnerException)
            if (e is ProcessExit or StepLimitExceeded) return true;
        return false;
    }

    private static readonly KeywordValue Killed = new("killed");

    // ---- links, monitors and signals. What belongs to a process is changed only on its own thread, so what changes
    // another process is done there, by RunOn.

    private long _lastRef;

    /// <summary>Links two processes, so that when either ends the other is told, or ended.</summary>
    public void Link(LispishProcess from, LispishProcess to)
    {
        if (from == to) return;
        if (to.Reason is not null)
        {
            // There is no one to link to, which is a signal that the process was not there.
            SignalHere(from, to.Pid, NoProc, kill: false);
            from.CheckDoom();
            return;
        }

        from.Related.Links.Add(to);
        RunOn(to, () =>
        {
            if (to.Reason is null)
            {
                to.Related.Links.Add(from);
                return;
            }

            // It ended before it could be told of the link, but it was there when the link was made, and may have ended
            // on a message sent since, so what is told is why it ended.
            var reason = to.Reason;
            RunOn(from, () =>
            {
                from.RelatedIfAny?.Links.Remove(to);
                SignalHere(from, to.Pid, reason, kill: false);
            });
        });
    }

    public void Unlink(LispishProcess from, LispishProcess to)
    {
        from.RelatedIfAny?.Links.Remove(to);
        RunOn(to, () => to.RelatedIfAny?.Links.Remove(from));
    }

    private static readonly KeywordValue NoProc = new("noproc");

    /// <summary>Makes the process tell the watcher, with a message, when it ends.</summary>
    public RefValue Monitor(LispishProcess watcher, LispishProcess target)
    {
        var reference = NewRef();
        if (target.Reason is not null)
        {
            watcher.Mailbox.Post(Down(reference, target.Pid, NoProc));
            return reference;
        }

        watcher.Related.Watching[reference.Id] = target;
        RunOn(target, () =>
        {
            if (target.Reason is null)
            {
                target.Related.Watchers[reference.Id] = watcher;
                return;
            }

            // It ended before it could be told of the monitor, but it was there when the monitor was made, and may have
            // ended on a message sent since, so what is told is why it ended.
            var reason = target.Reason;
            RunOn(watcher, () =>
            {
                watcher.RelatedIfAny?.Watching.Remove(reference.Id);
                watcher.Mailbox.Post(Down(reference, target.Pid, reason));
            });
        });
        return reference;
    }

    public void Demonitor(LispishProcess watcher, RefValue reference)
    {
        if (watcher.RelatedIfAny is not { } related || !related.Watching.Remove(reference.Id, out var target)) return;
        RunOn(target, () => target.RelatedIfAny?.Watchers.Remove(reference.Id));
    }

    private static List Down(RefValue reference, PidValue pid, SExprBase reason) =>
        new([new KeywordValue("down"), reference, pid, reason]);

    // ---- introspection

    /// <summary>The pids of the processes that are alive, in the order they were started.</summary>
    public IEnumerable<PidValue> Alive() => _processes.Values.Select(p => p.Pid).OrderBy(p => p.Id);

    /// <summary>What there is to know of a process, gathered where it runs, as only there is it not changing.</summary>
    public Task<SExprBase> Inspect(LispishProcess process, bool messages)
    {
        if (process.Reason is not null) return Task.FromResult(Describe(process, messages));
        var done = new TaskCompletionSource<SExprBase>(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Mailbox.Scheduler.Post(() =>
        {
            try
            {
                done.SetResult(Describe(process, messages));
            }
            catch (Exception error)
            {
                done.SetException(error);
            }
        });
        return done.Task;
    }

    private static SExprBase Describe(LispishProcess process, bool messages)
    {
        if (messages) return new List([.. process.Mailbox.Snapshot()]);
        return DotNet.MakeDictionary(null, null, Entries(process));
    }

    /// <summary>What <c>process-info</c> tells of a process, as pairs.</summary>
    internal static System.Collections.Generic.List<(SExprBase, SExprBase)> Entries(LispishProcess process)
    {
        var related = process.RelatedIfAny;
        var reason = process.Reason;
        SExprBase status = new KeywordValue(reason is not null ? "exited" : Current == process ? "running"
            : process.Mailbox.IsWaiting ? "waiting" : "runnable");
        var entries = new System.Collections.Generic.List<(SExprBase, SExprBase)>
        {
            (new KeywordValue("pid"), process.Pid),
            (new KeywordValue("status"), status),
            (new KeywordValue("reason"), reason ?? NilValue.Instance),
            (new KeywordValue("name"), process.Name is { } name ? new KeywordValue(name) : NilValue.Instance),
            (new KeywordValue("parent"), (SExprBase?)process.Parent ?? NilValue.Instance),
            (new KeywordValue("links"), new List([.. (related?.Links.Select(l => l.Pid) ?? []).OrderBy(p => p.Id)])),
            (new KeywordValue("monitoring"), new List([.. related?.Watching.Keys.Order().Select(id => (SExprBase)new RefValue(id)) ?? []])),
            (new KeywordValue("monitored-by"), new List([.. (related?.Watchers.Values.Select(w => w.Pid) ?? []).OrderBy(p => p.Id)])),
            (new KeywordValue("trap-exit"), (related?.Trapping ?? false) ? BooleanValue.True : BooleanValue.False),
            (new KeywordValue("mailbox-length"), new IntValue(process.Mailbox.Count)),
            (new KeywordValue("reductions"), new IntValue(process.Reductions)),
        };
        return entries;
    }

    /// <summary>The name a process was registered under, if it is alive and has one.</summary>
    public string? NameOf(long pid) => _processes.TryGetValue(pid, out var process) ? process.Name : null;

    // ---- groups

    /// <summary>Puts a process in a group, so that a message to the group reaches it, until it leaves or ends.</summary>
    public void Join(string group, LispishProcess process)
    {
        lock (_groups)
        {
            if (process.Reason is not null) throw new EvalException($"group-join: {process.Pid.ToSyntax()} is not alive", default);
            var members = _groups.TryGetValue(group, out var found) ? found : _groups[group] = [];
            if (members.Contains(process)) return;
            members.Add(process);
            (process.Groups ??= []).Add(group);
        }
    }

    public void Leave(string group, LispishProcess process)
    {
        lock (_groups) LeaveLocked(group, process);
    }

    private void LeaveLocked(string group, LispishProcess process)
    {
        process.Groups?.Remove(group);
        if (!_groups.TryGetValue(group, out var members)) return;
        members.Remove(process);
        if (members.Count == 0) _groups.Remove(group);
    }

    private void LeaveAll(LispishProcess process)
    {
        if (process.Groups is null) return;
        lock (_groups)
        {
            foreach (var group in process.Groups.ToArray()) LeaveLocked(group, process);
        }
    }

    /// <summary>The members of a group, in the order their processes were started.</summary>
    public LispishProcess[] Members(string group)
    {
        lock (_groups)
            return _groups.TryGetValue(group, out var members) ? [.. members.OrderBy(m => m.Pid.Id)] : [];
    }

    public IEnumerable<string> Groups()
    {
        lock (_groups) return [.. _groups.Keys.Order(StringComparer.Ordinal)];
    }

    // ---- names

    /// <summary>Gives a process a name that anything can send to, until the process ends.</summary>
    public void Register(string name, LispishProcess process)
    {
        lock (process)
        {
            if (process.Reason is not null) throw new EvalException($"register: {process.Pid.ToSyntax()} is not alive", default);
            if (process.Name is not null)
                throw new EvalException($"register: {process.Pid.ToSyntax()} already has a name, :{process.Name}", default);
            if (!_names.TryAdd(name, process)) throw new EvalException($"register: :{name} is already registered", default);
            process.Name = name;
        }
    }

    public bool Unregister(string name)
    {
        if (!_names.TryRemove(name, out var process)) return false;
        process.Name = null;
        return true;
    }

    // Before a process is known to have ended, so that whoever finds out can register the name again at once.
    private void ReleaseName(LispishProcess process)
    {
        LeaveAll(process);
        if (process.Name is { } name) _names.TryRemove(new KeyValuePair<string, LispishProcess>(name, process));
    }

    public LispishProcess? WhereIs(string name) => _names.GetValueOrDefault(name);

    public IEnumerable<string> Registered() => _names.Keys.Order(StringComparer.Ordinal);

    // What an ending tells those that are linked to it and those that watch it. It is done on the thread of the process
    // that ended, and what it tells of the others is done on theirs.
    private void Ended(LispishProcess process, SExprBase reason)
    {
        if (process.RelatedIfAny is not { } related) return;
        var links = related.Links.ToArray();
        var watchers = related.Watchers.ToArray();
        var watching = related.Watching.ToArray();
        related.Links.Clear();
        related.Watchers.Clear();
        related.Watching.Clear();
        foreach (var other in links)
        {
            RunOn(other, () =>
            {
                other.RelatedIfAny?.Links.Remove(process);
                SignalHere(other, process.Pid, reason, kill: false);
            });
        }

        foreach (var (id, watcher) in watchers)
        {
            RunOn(watcher, () =>
            {
                watcher.RelatedIfAny?.Watching.Remove(id);
                watcher.Mailbox.Post(Down(new RefValue(id), process.Pid, reason));
            });
        }

        foreach (var (id, target) in watching) RunOn(target, () => target.RelatedIfAny?.Watchers.Remove(id));
    }

    /// <summary>
    /// An exit signal to a process. One that traps exits is sent it as a message, as (:exit pid reason). Others end with
    /// its reason, unless it is normal, which they ignore. A kill ends even one that traps, with the reason killed.
    /// </summary>
    public void Signal(LispishProcess target, PidValue from, SExprBase reason, bool kill)
    {
        // A kill cannot be trapped, so it can be set from here. A process that is busy on its thread then gives way to it
        // where it next waits, and ends as killed even if its function returns first.
        if (kill) target.SetDoom(Killed);
        RunOn(target, () => SignalHere(target, from, reason, kill));
    }

    // The same, on the thread of the process that is signalled.
    private void SignalHere(LispishProcess target, PidValue from, SExprBase reason, bool kill)
    {
        if (target.Reason is not null) return;
        if (kill)
        {
            Doom(target, Killed);
            return;
        }

        // A kill that came along a link has done its work, and what is left of it is that the process was killed.
        if (reason is KeywordValue { Name: "kill" }) reason = Killed;
        if (target.RelatedIfAny is { Trapping: true })
        {
            target.Mailbox.Post(new List([new KeywordValue("exit"), from, reason]));
            return;
        }

        if (reason is KeywordValue { Name: "normal" }) return;
        Doom(target, reason);
    }

    // The process ends now, whatever it is waiting for, as it has no more say in it. What it is running may go on until
    // it next awaits, where it gives way, but it is not a process any more, and what was linked to it has been told.
    private void Doom(LispishProcess target, SExprBase reason)
    {
        target.SetDoom(reason);
        target.Mailbox.Interrupt(new ProcessExit(reason));
        _processes.TryRemove(target.Pid.Id, out _);
        ReleaseName(target);
        if (target.End(reason)) Ended(target, reason);
    }

    /// <summary>Sends an exit signal, from any thread. It is sent from the process that runs it, if there is one.</summary>
    public void Exit(PidValue target, SExprBase reason)
    {
        var from = Current?.Pid ?? new PidValue(0);
        var kill = reason is KeywordValue { Name: "kill" };
        if (target.Target is { } process) Signal(process, from, reason, kill);
    }

    /// <summary>Whether exit signals are made into messages for the process, and what it was.</summary>
    public static bool TrapExits(LispishProcess process, bool trap)
    {
        var before = process.Related.Trapping;
        process.Related.Trapping = trap;
        return before;
    }

    /// <summary>Ends every process and the thread, for a program that is finished with them.</summary>
    public bool HasAny => !_processes.IsEmpty;

    /// <summary>Whether a process has something to do, rather than having ended or waiting for a message.</summary>
    public bool IsBusy => _processes.Values.Any(p => p.Reason is null && !p.Mailbox.IsWaiting);

    public void Stop()
    {
        _names.Clear();
        lock (_groups) _groups.Clear();
        // The scheduler first, so that what ending a process wakes up is not run.
        foreach (var scheduler in _schedulers) scheduler.Stop();
        foreach (var process in _processes.Values.ToArray()) process.End(Killed);
        _processes.Clear();
        _schedulers = NewSchedulers();
    }
}

/// <summary>
/// What is sent to a process is a copy of it where it can be changed, so that two processes never share something that
/// one of them may change. A mutable-dict or a mutable-set is copied, with those inside it, and so is a list, vector, map, set or record
/// that holds one. Anything that cannot be changed is passed on as it is, which costs a look at what a list holds. Any
/// other .NET object is passed on as it is, so what it is for is up to the program.
/// </summary>
internal static class MessageCopy
{
    // What can hold itself, or be nested without end, is given up on after this many levels.
    private const int MaxDepth = 200;

    public static SExprBase Of(SExprBase message) => Of(message, 0);

    private static SExprBase Of(SExprBase message, int depth)
    {
        if (depth > MaxDepth)
            throw new EvalException("send: the message is nested too deeply, or holds itself", default);
        return message switch
        {
            DotNetObject { Value: { } value } when IsCollection(value) => new DotNetObject(Copy(value, depth)),
            List { IsEmpty: false } list => Items(list, depth, out var items) ? new List(items) : list,
            VectorValue vector => Items(vector.Items, depth, out var items) ? new VectorValue([.. items]) : vector,
            RecordValue record => Items(record.Values, depth, out var items)
                ? new RecordValue(record.Type, [.. items]) : record,
            SetValue set => Items(set.Items, depth, out var items) ? new SetValue([.. items]) : set,
            MapValue map => Entries(map, depth),
            FrameValue frame => Frame(frame, depth),
            FrameRows { Frame.IsImmutable: false } rows => rows with { Frame = Frame(rows.Frame, depth) },
            GroupedFrameValue grouped when !Evaluator.IsImmutable(grouped) => grouped with
            {
                Frame = Frame(grouped.Frame, depth),
                KeyColumns = [.. new FrameValue(grouped.KeyColumns, grouped.Count).Copied(c => Of(c, depth + 1)).Columns]
            },
            _ => message
        };
    }

    private static FrameValue Frame(FrameValue frame, int depth) => frame.Copied(cell => Of(cell, depth + 1));

    // The map, or a copy of it if a key or a value was copied.
    private static SExprBase Entries(MapValue map, int depth)
    {
        if (!Items(map.Items.SelectMany(e => new[] { e.Key, e.Value }), depth, out var flat)) return map;
        var copy = ImmutableDictionary.CreateBuilder<SExprBase, SExprBase>();
        for (var i = 0; i < flat.Length; i += 2) copy[flat[i]] = flat[i + 1];
        return new MapValue(copy.ToImmutable());
    }

    // Whether anything in the items was copied, and if so the items, which are the copies.
    private static bool Items(IEnumerable<SExprBase> original, int depth, out SExprBase[] items)
    {
        items = [.. original];
        var changed = false;
        for (var i = 0; i < items.Length; i++)
        {
            var copy = Of(items[i], depth + 1);
            if (ReferenceEquals(copy, items[i])) continue;
            items[i] = copy;
            changed = true;
        }

        return changed;
    }

    // The dictionaries and sets that Lispish makes. Any other collection is the program's own and is sent as it is.
    internal static bool IsCollection(object value) =>
        value.GetType() is { IsGenericType: true } type
        && type.GetGenericTypeDefinition() is var definition
        && (definition == typeof(Dictionary<,>) || definition == typeof(MutableDictionary<,>)
            || definition == typeof(HashSet<>));

    private static object? CopyOf(object? item, int depth) => item switch
    {
        SExprBase lisp => Of(lisp, depth + 1),
        { } other when IsCollection(other) => depth + 1 > MaxDepth
            ? throw new EvalException("send: the message is nested too deeply, or holds itself", default)
            : Copy(other, depth + 1),
        _ => item
    };

    // How a collection of a type is copied, found once as reflection is slow.
    private sealed record CopyPlan(System.Reflection.PropertyInfo? Comparer, System.Reflection.MethodInfo? Add);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, CopyPlan> CopyPlans = new();

    private static object Copy(object value, int depth)
    {
        var type = value.GetType();
        var plan = CopyPlans.GetOrAdd(type, static t => new CopyPlan(
            t.GetProperty("Comparer"), typeof(System.Collections.IDictionary).IsAssignableFrom(t) ? null : t.GetMethod(nameof(HashSet<int>.Add))));
        var comparer = plan.Comparer?.GetValue(value);
        var copy = comparer is null ? Activator.CreateInstance(type)! : Activator.CreateInstance(type, comparer)!;
        if (value is System.Collections.IDictionary dictionary)
        {
            var target = (System.Collections.IDictionary)copy;
            foreach (System.Collections.DictionaryEntry entry in dictionary) target[entry.Key] = CopyOf(entry.Value, depth);
            // Filled first, as what it holds has already been admitted.
            if (value is IKeptDictionary { Keeps: { } keeps }) ((IKeptDictionary)copy).Keep(null, keeps);
            return copy;
        }

        foreach (var item in (System.Collections.IEnumerable)value) plan.Add!.Invoke(copy, [CopyOf(item, depth)]);
        return copy;
    }
}
