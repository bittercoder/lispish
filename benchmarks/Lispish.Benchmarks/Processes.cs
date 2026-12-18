using BenchmarkDotNet.Attributes;
using Lispish;

/// <summary>
/// A stand-in for Erlang-style processes, to measure what one costs before there is a real scheduler: a Lispish async
/// function that waits for a message from a host mailbox and calls itself in tail position, which is the shape of a
/// receive loop. Sending 0 ends it, with the count of messages it had.
/// </summary>
public sealed class Processes
{
    private const string Source = """
        (define-async (proc box n)
          (let (m (await (mailbox-receive box)))
            (if (= m 0) n (await (proc box (+ n 1))))))
        """;

    private readonly Evaluator _evaluator = new();
    private readonly SExprBase _proc;

    public Processes()
    {
        _evaluator.Define("mailbox-receive",
            a => Evaluator.FromDotNet(((Mailbox)((DotNetObject)a[0]).Value!).Receive()));
        _evaluator.EvalAll(Source);
        _proc = _evaluator.EvalAll("proc");
    }

    public (Mailbox Box, Task<object?> Done) Start()
    {
        var box = new Mailbox();
        var result = _evaluator.Call(_proc, Evaluator.FromDotNet(box), Evaluator.FromDotNet(0L));
        return (box, (Task<object?>)((DotNetObject)result).Value!);
    }

    /// <summary>
    /// The bytes of managed heap that each of <paramref name="count"/> suspended processes keeps, the host's mailbox
    /// included. It is exact from run to run, unlike a rate, so it is what to compare when making them smaller.
    /// </summary>
    public static double RetainedBytes(int count)
    {
        var processes = new Processes();
        processes.Start().Box.Post(0L); // so that start-up work is not counted
        var before = Heap();
        var started = new (Mailbox Box, Task<object?> Done)[count];
        for (var i = 0; i < count; i++) started[i] = processes.Start();
        var after = Heap();
        foreach (var (box, _) in started) box.Post(0L);
        Task.WaitAll(started.Select(s => s.Done).ToArray());
        return (after - before) / (double)count;
    }

    private static long Heap()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(true);
    }
}

/// <summary>The same measurement of real processes: <c>spawn</c>, each waiting in a <c>receive</c>.</summary>
public static class RealProcesses
{
    /// <summary>The bytes of managed heap that each of <paramref name="count"/> processes waiting for a message keeps.</summary>
    public static double RetainedBytes(int count, bool hold = false)
    {
        var evaluator = new Evaluator();
        var ready = 0;
        evaluator.Define("ready", _ =>
        {
            Interlocked.Increment(ref ready);
            return NilValue.Instance;
        });
        evaluator.EvalAll("(define start (lambda () (spawn (async-lambda () (ready) (receive :go nil)))))");
        var start = evaluator.EvalAll("start");

        // One first, so that start-up work is not counted.
        var first = evaluator.Call(start);
        while (Volatile.Read(ref ready) < 1) Thread.Sleep(1);
        Thread.Sleep(50);

        var before = Heap();
        var pids = new SExprBase[count];
        for (var i = 0; i < count; i++) pids[i] = evaluator.Call(start);
        while (Volatile.Read(ref ready) < count + 1) Thread.Sleep(1);
        Thread.Sleep(50);
        var after = Heap();

        if (hold)
        {
            // For taking a heap dump of them, as with dotnet-gcdump collect -p.
            Console.WriteLine($"PID {System.Environment.ProcessId} holding {count:N0} processes");
            Thread.Sleep(90_000);
        }

        evaluator.StopProcesses();
        GC.KeepAlive(pids);
        GC.KeepAlive(first);
        return (after - before) / (double)count;
    }

    private static long Heap()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(true);
    }
}

/// <summary>A queue and a task to wait on, as a process's mailbox will be.</summary>
public sealed class Mailbox
{
    private readonly Queue<object?> _queue = new();
    private TaskCompletionSource<object?>? _waiting;

    public Task<object?> Receive()
    {
        lock (_queue)
        {
            if (_queue.Count > 0) return Task.FromResult(_queue.Dequeue());
            _waiting = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _waiting.Task;
        }
    }

    public void Post(object? message)
    {
        TaskCompletionSource<object?>? waiting;
        lock (_queue)
        {
            if (_waiting is null)
            {
                _queue.Enqueue(message);
                return;
            }

            waiting = _waiting;
            _waiting = null;
        }

        waiting.SetResult(message);
    }
}

/// <summary>The cost of starting processes, and of sending them messages, in time and in allocation.</summary>
[MemoryDiagnoser]
public class ProcessBenchmarks
{
    private const int Count = 1000;
    private Processes _processes = null!;

    [GlobalSetup]
    public void Setup() => _processes = new Processes();

    /// <summary>Starts processes that wait, then ends them. The allocation is per <see cref="Count"/> processes.</summary>
    [Benchmark]
    public void StartAndEnd()
    {
        var started = new (Mailbox Box, Task<object?> Done)[Count];
        for (var i = 0; i < Count; i++) started[i] = _processes.Start();
        foreach (var (box, _) in started) box.Post(0L);
        Task.WaitAll(started.Select(s => s.Done).ToArray());
    }

    /// <summary>One process is sent messages one at a time, each waiting for the process to have taken it.</summary>
    [Benchmark]
    public void Messages()
    {
        var (box, done) = _processes.Start();
        for (var i = 0; i < Count; i++) box.Post(1L);
        box.Post(0L);
        done.Wait();
    }
}
