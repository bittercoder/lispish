using System.Collections.Concurrent;
using Lispish;

namespace Lispish.Tests;

/// <summary>
/// Processes on more than one thread. What a process does is the same, so these run what the other tests do with the
/// processes spread over four threads, and look for what only runs in parallel can break: signals that cross threads,
/// links made as one of the two ends, and the evaluator itself being used by several threads at once.
/// </summary>
[Collection(RunsAloneCollection.Name)]
public class MultiThreadTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 4 };
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentQueue<Exception> _crashes = new();

    public MultiThreadTests()
    {
        _evaluator.Define("log", args =>
        {
            _log.Enqueue(string.Join(" ", args.Select(a => a is StringValue s ? s.Value : a.ToSyntax())));
            return NilValue.Instance;
        });
        _evaluator.Define("thread-id", _ => new IntValue(System.Environment.CurrentManagedThreadId));
        _evaluator.Define("sleep", args =>
        {
            Thread.Sleep((int)((IntValue)args[0]).Value);
            return NilValue.Instance;
        });
        _evaluator.ProcessCrashed = (_, error) => _crashes.Enqueue(error);
        _evaluator.Define("log-count", args => Evaluator.FromDotNet(Task.Run(async () =>
        {
            var count = (int)((IntValue)args[0]).Value;
            while (_log.Count < count) await Task.Delay(2);
        })));
    }

    public void Dispose() => _evaluator.StopProcesses();

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(60))).ToSyntax();

    private string[] Log => [.. _log];

    // ---- the setting

    [Fact]
    public void ThereIsOneThreadPerCoreUnlessItIsSaid()
    {
        using var own = new Evaluator();
        Assert.Equal(System.Environment.ProcessorCount, own.ProcessThreads);
    }

    [Fact]
    public void AtLeastOneThreadIsNeeded()
    {
        using var own = new Evaluator();
        Assert.Throws<ArgumentOutOfRangeException>(() => own.ProcessThreads = 0);
    }

    [Fact]
    public async Task ThreadsCannotBeChangedOnceProcessesHaveStarted()
    {
        await Run("(spawn (async-lambda () nil))");
        Assert.Throws<InvalidOperationException>(() => _evaluator.ProcessThreads = 2);
    }

    // ---- running in parallel

    [Fact]
    public async Task AKillSentToABusyProcessIsTheReasonItEnded() =>
        Assert.Equal(":killed", await Run("""
            (define busy (spawn (lambda () (log "started") (sleep 300))))
            (await (log-count 1))
            (exit busy :kill)
            (await (wait-exit busy))
            """));

    [Fact]
    public async Task ProcessesRunOnMoreThanOneThread()
    {
        await Run("""
            (define-async (worker) (receive :go (log (thread-id))))
            (define ps (apply list (map (lambda (i) (spawn worker)) (range 0 8))))
            (doseq (p ps) (send p :go))
            (doseq (p ps) (await (wait-exit p)))
            """);
        Assert.Equal(8, Log.Length);
        Assert.True(Log.Distinct().Count() > 1, string.Join(",", Log));
    }

    [Fact]
    public async Task AProcessThatBlocksItsThreadDoesNotStopOneOnAnother()
    {
        await Run("""
            (define slow (spawn (async-lambda () (sleep 400) (log "slow"))))
            (define quick (spawn (async-lambda () (log "quick"))))
            (await (wait-exit quick))
            (await (wait-exit slow))
            """);
        Assert.Equal(["quick", "slow"], Log);
    }

    // ---- messages and servers

    [Fact]
    public async Task ManyClientsCallOneServerFromManyThreads()
    {
        await Run("""
            (defserver counter
              (init (n) n)
              (call :get n (reply n n))
              (call (list :add k) n (reply :ok (+ n k))))
            (define c (spawn counter 0))
            (define-async (client times)
              (if (> times 0)
                  (do (await (call c (list :add 1)))
                      (await (client (- times 1))))))
            (define me (spawn (async-lambda ()
                                (let (clients (apply list (map (lambda (i) (spawn-monitor client 100)) (range 0 20))))
                                  (doseq (c clients) (receive (list :down r p reason) nil))
                                  (log (await (call c :get)))))))
            (await (wait-exit me))
            """);
        Assert.Equal(["2000"], Log);
    }

    [Fact]
    public async Task MessagesFromOneProcessArriveInTheOrderSent()
    {
        await Run("""
            (define-async (collect n seen)
              (if (= n 0)
                  (log (apply str (map (lambda (x) (str x ",")) (reverse seen))))
                  (receive m (await (collect (- n 1) (cons m seen))))))
            (define sink (spawn collect 200 (list)))
            (define source (spawn (async-lambda ()
                                    (doseq (i (range 0 200)) (send sink i)))))
            (await (wait-exit sink))
            """);
        var expected = string.Concat(Enumerable.Range(0, 200).Select(i => i + ","));
        Assert.Equal([expected], Log);
    }

    // ---- links, monitors and signals across threads

    [Fact]
    public async Task ALinkedCrashEndsProcessesOnOtherThreads()
    {
        var reason = await Run("""
            (define-async (link-to next)
              (link next)
              (log "linked")
              (receive :never nil))
            (define tail-end (spawn (async-lambda () (receive :never nil))))
            (define ps (reduce (lambda (next i) (spawn link-to next)) tail-end (range 0 7)))
            (define first-one ps)
            (await (log-count 7))
            (exit tail-end :boom)
            (await (wait-exit first-one))
            """);
        Assert.Equal(":boom", reason);
    }

    [Fact]
    public async Task EveryEndOfALinkedChildIsToldToAParentThatTrapsExits()
    {
        await Run("""
            (define-async (collect-exits n told)
              (if (= n 0)
                  told
                  (receive (list :exit from reason) :when (equals reason :done)
                           (await (collect-exits (- n 1) (+ told 1))))))
            (define me (spawn (async-lambda ()
                                (trap-exit true)
                                (doseq (i (range 0 200))
                                  (spawn-link (async-lambda () (exit :done))))
                                (let (told (await (collect-exits 200 0)))
                                  (log told)))))
            (await (wait-exit me))
            """);
        Assert.Equal(["200"], Log);
    }

    [Fact]
    public async Task EveryEndOfAMonitoredProcessIsToldWhateverThreadItWasOn()
    {
        await Run("""
            (define-async (count-downs n)
              (if (= n 0)
                  :all
                  (receive (list :down r p reason) (await (count-downs (- n 1))))))
            (define me (spawn (async-lambda ()
                                (doseq (i (range 0 300))
                                  (spawn-monitor (async-lambda () nil)))
                                (log (await (count-downs 300))))))
            (await (wait-exit me))
            """);
        Assert.Equal([":all"], Log);
    }

    [Fact]
    public async Task LinkingToAProcessThatEndsAtTheSameTimeIsAlwaysSeen()
    {
        await Run("""
            (define-async (count-exits n told)
              (if (= n 0)
                  told
                  (receive (list :exit from reason) (await (count-exits (- n 1) (+ told 1))))))
            (define me (spawn (async-lambda ()
                                (trap-exit true)
                                (let (gone (apply list (map (lambda (i) (spawn (async-lambda () nil))) (range 0 200))))
                                  (doseq (p gone) (link p))
                                  (log (await (count-exits 200 0)))))))
            (await (wait-exit me))
            """);
        Assert.Equal(["200"], Log);
    }

    [Fact]
    public async Task SupervisorsRestartChildrenOnOtherThreads()
    {
        await Run("""
            (define-async (worker name) (log "start" name) (receive :never nil))
            (define result nil)
            (define-async (children-of sup)
              (let (p (spawn (async-lambda () (set! result (await (call sup :which-children))))))
                (await (wait-exit p))
                result))
            (define sup (spawn supervisor :one-for-all
                               (list (child :a worker :a) (child :b worker :b) (child :c worker :c) (child :d worker :d))))
            (await (System.Threading.Tasks.Task:Delay 100))
            (exit (second (first (await (children-of sup)))) :boom)
            (await (System.Threading.Tasks.Task:Delay 300))
            (exit sup :shutdown)
            (await (wait-exit sup))
            """);
        Assert.Equal(8, Log.Length);
    }

    [Fact]
    public async Task StoppingProcessesOnAllThreadsReportsNoCrash()
    {
        for (var round = 0; round < 10; round++)
        {
            await Run("""
                (define-async (idle) (receive :never nil))
                (doseq (i (range 0 20)) (spawn idle))
                """);
            _evaluator.StopProcesses();
        }

        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Empty(_crashes);
    }

    // ---- the evaluator used by several threads at once

    [Fact]
    public async Task ManyProcessesEvaluateMacrosAndFunctionsAtTheSameTime()
    {
        await Run("""
            (define-async (fib n) (if (< n 2) n (+ (await (fib (- n 1))) (await (fib (- n 2))))))
            (defrecord point (x y))
            (defunion shape (circle r) (rect w h))
            (define (area s) (match s (circle r) (* r r 3) (rect w h) (* w h)))
            (define-async (work i)
              (let (a (await (fib 12))
                    p (point i (* i 2))
                    s (if (even? i) (circle i) (rect i 2)))
                (log (str i ":" a ":" (+ (point-x p) (point-y p)) ":" (area s) ":" (apply + (map inc (list 1 2 3)))))))
            (define-async (wait-all ps) (unless (empty? ps) (await (wait-exit (first ps))) (await (wait-all (rest ps)))))
            (await (wait-all (apply list (map (lambda (i) (spawn work i)) (range 0 100)))))
            """);
        Assert.Empty(_crashes);
        Assert.Equal(100, Log.Length);
        var expected = Enumerable.Range(0, 100).Select(i => $"{i}:144:{i * 3}:{(i % 2 == 0 ? i * i * 3 : i * 2)}:9").Order(StringComparer.Ordinal);
        Assert.Equal(expected, Log.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ProcessesThatDefineTypesAtTheSameTimeLoseNone()
    {
        var spawns = string.Concat(Enumerable.Range(0, 200).Select(i =>
            $"(spawn (async-lambda () (defrecord rec{i} (x y)) (log (rec{i}-x (rec{i} {i} 2)))))\n"));
        await Run(spawns + "(await (log-count 200))");
        Assert.Empty(_crashes);
        Assert.Equal(Enumerable.Range(0, 200).Select(i => i.ToString()).Order(StringComparer.Ordinal),
            Log.Order(StringComparer.Ordinal));
    }
}
