using System.Collections.Concurrent;
using Lispish;

namespace Lispish.Tests;

/// <summary>
/// Processes: spawn, send, self and receive, with selective receive and a timeout. Every process runs on one thread of
/// its own, which is what makes these deterministic.
/// </summary>
[Collection(RunsAloneCollection.Name)]
public class ProcessTests : IDisposable
{
    private const string Messages = """
        (defunion message (ping from) (pong n) (add n) (total from) (stop))
        """;

    private readonly Evaluator _evaluator = new() { ProcessThreads = 1 };
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentQueue<Exception> _crashes = new();
    private readonly List<WeakReference> _weak = [];
    private int _ticks;
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ProcessTests()
    {
        _evaluator.Define("log", args =>
        {
            _log.Enqueue(string.Join(" ", args.Select(a => a is StringValue s ? s.Value : a.ToSyntax())));
            return NilValue.Instance;
        });
        // A task that is done when the log has the line, so that a test waits for what a process did, not for a time.
        _evaluator.Define("logged", args => Evaluator.FromDotNet(Task.Run(async () =>
        {
            var line = ((StringValue)args[0]).Value;
            while (!_log.Contains(line)) await Task.Delay(2);
        })));
        // A process that waits at the gate starts on what has been sent to it only when the test opens it.
        _evaluator.Define("gate", _ => Evaluator.FromDotNet(_gate.Task));
        _evaluator.Define("open-gate", _ =>
        {
            _gate.SetResult();
            return NilValue.Instance;
        });
        // An object that a test can find out is still held, and a count of how often a guard ran.
        _evaluator.Define("make-weak", _ =>
        {
            var thing = new object();
            lock (_weak) _weak.Add(new WeakReference(thing));
            return Evaluator.FromDotNet(thing);
        });
        _evaluator.Define("tick", _ =>
        {
            Interlocked.Increment(ref _ticks);
            return BooleanValue.True;
        });
        _evaluator.Define("same?", args => args[0] == args[1] ? BooleanValue.True : BooleanValue.False);
        _evaluator.Define("thread-id", _ => new IntValue(System.Environment.CurrentManagedThreadId));
        _evaluator.ProcessCrashed = (_, error) => _crashes.Enqueue(error);
    }

    public void Dispose() => _evaluator.StopProcesses();

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(Messages + "\n" + source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    private string[] Log => [.. _log];

    // ---- spawn

    [Fact]
    public async Task SpawnGivesAPid() =>
        Assert.Equal("true", await Run("(pid? (spawn (async-lambda () nil)))"));

    [Fact]
    public async Task APidIsNotAnythingElse() =>
        Assert.Equal("false", await Run("(pid? :a)"));

    [Fact]
    public async Task APidIsAType() =>
        Assert.Equal("(:a-pid :other)", await Run("""
            (defgeneric describe (x))
            (defmethod describe ((x pid)) :a-pid)
            (defmethod describe (x) :other)
            (list (describe (spawn (async-lambda () nil))) (describe 1))
            """));

    [Fact]
    public async Task SpawnRunsTheFunctionWithTheArguments()
    {
        await Run("""
            (define p (spawn (async-lambda (a b) (log "sum" (+ a b))) 3 4))
            (await (wait-exit p))
            """);
        Assert.Equal(["sum 7"], Log);
    }

    [Fact]
    public async Task SpawnRunsAFunctionThatIsNotAsync()
    {
        await Run("""
            (define p (spawn (lambda () (log "plain"))))
            (await (wait-exit p))
            """);
        Assert.Equal(["plain"], Log);
    }

    [Fact]
    public async Task APidShowsItsNumber()
    {
        var shown = await Run("(str (spawn (async-lambda () nil)))");
        Assert.Matches(@"^""#<pid \d+>""$", shown);
    }

    [Fact]
    public async Task EachPidIsDifferentAndEqualsItself() =>
        Assert.Equal("(false true)", await Run("""
            (let (a (spawn (async-lambda () nil)) b (spawn (async-lambda () nil)))
              (list (equals a b) (equals a a)))
            """));

    // ---- exit

    [Fact]
    public async Task AProcessThatReturnsExitsNormally() =>
        Assert.Equal(":normal", await Run("""
            (define p (spawn (async-lambda () 42)))
            (await (wait-exit p))
            """));

    [Fact]
    public async Task AProcessThatReturnsATaskLastsAsLongAsTheTask()
    {
        await Run("""
            (define p (spawn (async-lambda () (log "started") (gate))))
            (await (logged "started"))
            """);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal("true", await Run("(process-alive? p)"));
        Assert.Equal("(false :normal)", await Run("""
            (open-gate)
            (define reason (await (wait-exit p)))
            (list (process-alive? p) reason)
            """));
    }

    [Fact]
    public async Task ExitReasonIsNilWhileTheProcessIsAlive() =>
        Assert.Equal("(nil true :normal false)", await Run("""
            (define p (spawn (async-lambda () (receive :go nil))))
            (define before (exit-reason p))
            (define alive (process-alive? p))
            (send p :go)
            (define reason (await (wait-exit p)))
            (list before alive reason (process-alive? p))
            """));

    [Fact]
    public async Task WaitingForAProcessThatHasExitedGivesItsReason() =>
        Assert.Equal(":normal", await Run("""
            (define p (spawn (async-lambda () nil)))
            (await (wait-exit p))
            (await (wait-exit p))
            """));

    [Fact]
    public async Task AProcessThatThrowsExitsWithTheError()
    {
        var reason = await Run("""
            (define p (spawn (async-lambda () (throw (new System.InvalidOperationException "boom")))))
            (await (wait-exit p))
            """);
        Assert.StartsWith("(:error ", reason);
        Assert.Contains("boom", reason);
        Assert.Contains("boom", Assert.Single(_crashes).Message);
    }

    [Fact]
    public async Task ACrashedProcessDoesNotStopTheOthers()
    {
        await Run("""
            (define bad (spawn (async-lambda () (throw (new System.InvalidOperationException "boom")))))
            (define good (spawn (async-lambda () (log "still here"))))
            (await (wait-exit bad))
            (await (wait-exit good))
            """);
        Assert.Equal(["still here"], Log);
    }

    // ---- self

    [Fact]
    public async Task SelfIsThePidSpawnGave() =>
        Assert.Equal("true", await Run("""
            (define seen nil)
            (define p (spawn (async-lambda () (set! seen (self)))))
            (await (wait-exit p))
            (equals seen p)
            """));

    [Fact]
    public async Task SelfOutsideAProcessIsAnError()
    {
        var error = await Assert.ThrowsAsync<EvalException>(() => Run("(self)"));
        Assert.Contains("self: not in a process", error.Detail);
    }

    // ---- send and receive

    [Fact]
    public async Task AMessageIsReceived()
    {
        await Run("""
            (define p (spawn (async-lambda () (receive :hello (log "got hello")))))
            (send p :hello)
            (await (wait-exit p))
            """);
        Assert.Equal(["got hello"], Log);
    }

    [Fact]
    public async Task SendGivesTheMessage() =>
        Assert.Equal(":hello", await Run("(send (spawn (async-lambda () nil)) :hello)"));

    [Fact]
    public async Task AMessageSentBeforeTheReceiverIsWaitingIsKept()
    {
        await Run("""
            (define p (spawn (async-lambda () (receive :a (log "a")) (receive :b (log "b")))))
            (send p :a)
            (send p :b)
            (await (wait-exit p))
            """);
        Assert.Equal(["a", "b"], Log);
    }

    [Fact]
    public async Task MessagesAreReceivedInTheOrderTheyWereSent()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (dotimes (i 5) (receive (long n) (log "n" n))))))
            (dotimes (i 5) (send p i))
            (await (wait-exit p))
            """);
        Assert.Equal(["n 0", "n 1", "n 2", "n 3", "n 4"], Log);
    }

    [Fact]
    public async Task ReceiveGivesTheValueOfTheClause() =>
        Assert.Equal("7", await Run("""
            (define out nil)
            (define p (spawn (async-lambda () (set! out (receive (long n) (+ n 1))))))
            (send p 6)
            (await (wait-exit p))
            out
            """));

    [Fact]
    public async Task APatternNamesWhatItBindsInAMessage()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (receive (add n) (log "add" n)
                                        (stop) (log "stop")))))
            (send p (add 5))
            (await (wait-exit p))
            """);
        Assert.Equal(["add 5"], Log);
    }

    [Fact]
    public async Task AGuardChoosesBetweenClauses()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (dotimes (i 2)
                                 (receive (long n) :when (even? n) (log "even" n)
                                          (long n) (log "odd" n))))))
            (send p 3)
            (send p 4)
            (await (wait-exit p))
            """);
        Assert.Equal(["odd 3", "even 4"], Log);
    }

    [Fact]
    public async Task ElseTakesAnyMessage()
    {
        await Run("""
            (define p (spawn (async-lambda () (receive :a (log "a") :else (log "other")))))
            (send p :zzz)
            (await (wait-exit p))
            """);
        Assert.Equal(["other"], Log);
    }

    // ---- selective receive

    [Fact]
    public async Task AReceiveSkipsMessagesNoClauseMatches()
    {
        await Run("""
            (define p (spawn (async-lambda () (receive :b (log "b")))))
            (send p :a)
            (send p :b)
            (await (wait-exit p))
            """);
        Assert.Equal(["b"], Log);
    }

    [Fact]
    public async Task SkippedMessagesAreReceivedByALaterReceiveInTheirOrder()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (receive :last (log "last"))
                               (receive :x (log "x"))
                               (receive :y (log "y"))
                               (receive :z (log "z")))))
            (send p :x)
            (send p :y)
            (send p :z)
            (send p :last)
            (await (wait-exit p))
            """);
        Assert.Equal(["last", "x", "y", "z"], Log);
    }

    [Fact]
    public async Task AMessageThatArrivesWhileWaitingIsTestedToo()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (receive :wanted (log "wanted")))))
            (send p :other)
            (await (System.Threading.Tasks.Task:Delay 50))
            (send p :wanted)
            (await (wait-exit p))
            """);
        Assert.Equal(["wanted"], Log);
    }

    [Fact]
    public async Task ReceiveInALoopHandlesManyMessagesWithoutGrowingTheStack()
    {
        await Run("""
            (define-async (count-up n)
              (receive (add k) (await (count-up (+ n k)))
                       (stop) n))
            (define p (spawn (async-lambda () (log "total" (await (count-up 0))))))
            (dotimes (i 20000) (send p (add 1)))
            (send p (stop))
            (await (wait-exit p))
            """);
        Assert.Equal(["total 20000"], Log);
    }

    [Fact]
    public async Task AServerKeepsStateInItsLoop()
    {
        await Run("""
            (define-async (server n)
              (receive (add k) (await (server (+ n k)))
                       (total from) (do (send from (pong n)) (await (server n)))
                       (stop) nil))
            (define s (spawn server 0))
            (define client
              (spawn (async-lambda ()
                       (send s (add 5))
                       (send s (add 6))
                       (send s (total (self)))
                       (receive (pong n) (log "total" n))
                       (send s (stop)))))
            (await (wait-exit client))
            (await (wait-exit s))
            """);
        Assert.Equal(["total 11"], Log);
    }

    // ---- timeout

    [Fact]
    public async Task AfterRunsWhenNothingMatchesInTime()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (receive :never (log "never")
                                        (after 30 (log "timed out"))))))
            (await (wait-exit p))
            """);
        Assert.Equal(["timed out"], Log);
    }

    [Fact]
    public async Task AfterWaitsAboutAsLongAsItWasToldTo()
    {
        var started = DateTime.UtcNow;
        await Run("""
            (define p (spawn (async-lambda () (receive (after 150 nil)))))
            (await (wait-exit p))
            """);
        Assert.True(DateTime.UtcNow - started >= TimeSpan.FromMilliseconds(120));
    }

    [Fact]
    public async Task AfterZeroTakesAMessageThatIsThere()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (receive :go (log "go"))
                               (receive :a (log "a") (after 0 (log "none")))
                               (receive :a (log "a") (after 0 (log "none"))))))
            (send p :a)
            (send p :go)
            (await (wait-exit p))
            """);
        Assert.Equal(["go", "a", "none"], Log);
    }

    [Fact]
    public async Task AMessageThatArrivesAfterTheTimeoutIsKept()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (receive :late (log "late") (after 20 (log "timed out")))
                               (receive :late (log "late")))))
            (await (logged "timed out"))
            (send p :late)
            (await (wait-exit p))
            """);
        Assert.Equal(["timed out", "late"], Log);
    }

    [Fact]
    public async Task AMessageBeforeTheTimeoutWinsAndTheTimerDoesNotFireLater()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (receive :a (log "a") (after 100 (log "timed out")))
                               (receive :never (log "never") (after 200 (log "second timeout"))))))
            (send p :a)
            (await (wait-exit p))
            """);
        Assert.Equal(["a", "second timeout"], Log);
    }

    // ---- many processes on one thread

    [Fact]
    public async Task ProcessesThatAreAliveTogetherRunOnOneThreadThatIsNotTheCallers()
    {
        await Run("""
            (define ps (apply list (map (lambda (i) (spawn (async-lambda () (receive :go (log "thread" (thread-id)))))) (range 20))))
            (doseq (p ps) (send p :go))
            (doseq (p ps) (await (wait-exit p)))
            """);
        var threads = Log.Select(l => l.Split(' ')[1]).Distinct().ToArray();
        Assert.Equal(20, Log.Length);
        Assert.Single(threads);
        Assert.NotEqual(System.Environment.CurrentManagedThreadId.ToString(), threads[0]);
    }

    [Fact]
    public async Task TwoProcessesCanPassMessagesBackAndForth()
    {
        await Run("""
            (define ponger
              (spawn (async-lambda ()
                       (dotimes (i 1000)
                         (receive (ping from) (send from (pong i)))))))
            (define pinger
              (spawn (async-lambda ()
                       (dotimes (i 1000)
                         (send ponger (ping (self)))
                         (receive (pong n) nil))
                       (log "done"))))
            (await (wait-exit pinger))
            """);
        Assert.Equal(["done"], Log);
    }

    [Fact]
    public async Task TenThousandProcessesCanWaitAtOnce() =>
        Assert.Equal("10000", await Run("""
            (define done (spawn (async-lambda ()
                                  (let (n 0)
                                    (dotimes (i 10000) (receive (pong k) (set! n (+ n 1))))
                                    (log "all" n)))))
            (define ps (apply list (map (lambda (i) (spawn (async-lambda () (receive :go (send done (pong i)))))) (range 10000))))
            (doseq (p ps) (send p :go))
            (await (wait-exit done))
            10000
            """));

    [Fact]
    public async Task ASendToAProcessThatHasExitedIsDropped() =>
        Assert.Equal(":ok", await Run("""
            (define p (spawn (async-lambda () nil)))
            (await (wait-exit p))
            (send p :late)
            :ok
            """));

    [Fact]
    public async Task ReceiveInAFunctionThatIsNotAsyncSaysWhyItCannotWait()
    {
        await Run("""
            (define p (spawn (async-lambda () (try ((lambda () (receive :a nil))) (catch System.Exception e (log (.Message e)))))))
            (await (wait-exit p))
            """);
        Assert.Contains("await can only be used", Assert.Single(Log));
    }

    [Fact]
    public async Task AGuardThatThrowsLosesNoMessage()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (await (gate))
                               (try (receive (long n) :when (throw (new System.InvalidOperationException "guard")) :x)
                                    (catch System.InvalidOperationException e (log "caught")))
                               (receive :a (log "a") :b (log "b")))))
            (send p 1)
            (send p :a)
            (send p :b)
            (open-gate)
            (await (wait-exit p))
            """);
        Assert.Equal(["caught", "a"], Log);
    }

    [Fact]
    public async Task AWaitTooLongToCountIsAnError()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (try (receive (after 99999999999 nil))
                                    (catch System.Exception e (log (.Message e)))))))
            (await (wait-exit p))
            """);
        Assert.Contains("too long", Assert.Single(Log));
    }

    // ---- what a process holds, and what a guard sees

    private int AliveWeak()
    {
        for (var i = 0; i < 4; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        lock (_weak) return _weak.Count(w => w.IsAlive);
    }

    [Fact]
    public async Task AMessageSentToAProcessThatHasEndedIsNotKept()
    {
        await Run("""
            (define p (spawn (async-lambda () nil)))
            (await (wait-exit p))
            (send p (make-weak))
            (send p (list 1 (make-weak)))
            nil
            """);
        Assert.Equal(0, AliveWeak());
    }

    [Fact]
    public async Task MessagesLeftInTheMailboxWhenAProcessEndsAreNotKept()
    {
        await Run("""
            (define p (spawn (async-lambda () (receive :go nil))))
            (send p (make-weak))
            (send p :go)
            (await (wait-exit p))
            """);
        Assert.Equal(0, AliveWeak());
    }

    [Fact]
    public async Task ProcessesCanBeStartedAgainAfterStopProcesses()
    {
        await Run("(define one (spawn (async-lambda () (receive :never nil))))");
        _evaluator.StopProcesses();
        await Run("""
            (define second (spawn (async-lambda () (log "second ran"))))
            (await (wait-exit second))
            """);
        Assert.Equal(["second ran"], Log);
    }

    [Fact]
    public async Task AGuardRunsOnceForTheMessageThatIsTaken()
    {
        await Run("""
            (define p (spawn (async-lambda () (receive (long n) :when (tick) (log "got" n)))))
            (send p 7)
            (await (wait-exit p))
            """);
        Assert.Equal(["got 7"], Log);
        Assert.Equal(1, Volatile.Read(ref _ticks));
    }

    [Fact]
    public async Task AGuardSeesTheProcessThatReceivesWhateverSentTheMessage()
    {
        await Run("""
            (define me nil)
            (define p (spawn (async-lambda ()
                               (log "ready")
                               (receive (long n) :when (equals (self) me) (log "mine" n)))))
            (set! me p)
            (await (logged "ready"))
            (await (System.Threading.Tasks.Task:Delay 50))
            (send p 5)
            (await (wait-exit p))
            """);
        Assert.Equal(["ready", "mine 5"], Log);
        Assert.Empty(_crashes);
    }

    [Fact]
    public async Task MessagesThatWereRefusedAreNotTestedAgainByEachNewOne()
    {
        await Run("""
            (define p (spawn (async-lambda ()
                               (receive (long n) :when (and (tick) (= n -1)) (log "found")))))
            """);
        for (var i = 0; i < 30; i++)
        {
            await _evaluator.EvalAllAsync($"(send p {i})").WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var until = DateTime.UtcNow.AddSeconds(10);
            while (Volatile.Read(ref _ticks) < i + 1 && DateTime.UtcNow < until) await Task.Delay(2, TestContext.Current.CancellationToken);
        }

        await _evaluator.EvalAllAsync("(send p -1)").WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await _evaluator.EvalAllAsync("(await (wait-exit p))").WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(["found"], Log);
        Assert.Equal(31, Volatile.Read(ref _ticks)); // once for each message, and not again for those before it
    }

    // ---- found in review

    [Fact]
    public async Task StoppingProcessesThatWaitReportsNoCrash()
    {
        for (var round = 0; round < 20; round++)
        {
            await Run("""
                (define p (spawn (async-lambda () (receive :never nil))))
                (define q (spawn (async-lambda () (receive :never nil (after 100000 nil)))))
                """);
            _evaluator.StopProcesses();
        }

        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Empty(_crashes);
    }

    [Fact]
    public async Task AGuardThatAwaitsIsAnErrorThatSaysSo()
    {
        var reason = await Run("""
            (define p (spawn (async-lambda () (receive (long x) :when (await (System.Threading.Tasks.Task:Delay 1)) nil))))
            (await (wait-exit p))
            """);
        Assert.Contains("guard", reason);
    }

    [Fact]
    public async Task AMessageThatHoldsItselfIsAnErrorAndNotAStackOverflow()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (define d (mutable-dict))
            (.Add d "self" d)
            (define p (spawn (async-lambda () (receive :never nil))))
            (send p d)
            """));
        Assert.Contains("send", error.Message);
    }

    [Fact]
    public async Task OtherDotNetCollectionsAreSentAsTheyAre()
    {
        await Run("""
            (define sorted (new System.Collections.SortedList))
            (define p (spawn (async-lambda () (receive m (log (same? m sorted))))))
            (send p sorted)
            (await (wait-exit p))
            """);
        Assert.Equal(["true"], Log);
    }

    // ---- processes take turns

    [Fact]
    public async Task AProcessThatLoopsWithoutWaitingLetsAnotherRun()
    {
        await Run("""
            (define-async (spin n) (if (> n 0) (await (spin (- n 1))) (log "spun")))
            (define a (spawn spin 200000))
            (define b (spawn (async-lambda () (log "quick"))))
            (await (wait-exit a))
            (await (wait-exit b))
            """);
        Assert.Equal(["quick", "spun"], Log);
    }

    [Fact]
    public async Task TwoProcessesThatLoopWithoutWaitingProgressTogether()
    {
        await Run("""
            (define-async (spin name n) (if (> n 0) (await (spin name (- n 1))) (log "done" name)))
            (define a (spawn spin "a" 100000))
            (define b (spawn spin "b" 100))
            (await (wait-exit a))
            """);
        Assert.Equal(["done b", "done a"], Log);
    }

    [Fact]
    public async Task APreemptedProcessKeepsItsOwnProcess()
    {
        await Run("""
            (define-async (spin n) (if (> n 0) (await (spin (- n 1))) (self)))
            (define p (spawn (async-lambda () (log (equals (await (spin 50000)) (self))))))
            (await (wait-exit p))
            """);
        Assert.Equal(["true"], Log);
    }

    // ---- what is sent is copied, if it can be changed

    [Fact]
    public async Task ADictThatIsChangedAfterItWasSentIsReceivedAsItWas()
    {
        await Run("""
            (define d (mutable-dict (:a 1)))
            (define p (spawn (async-lambda () (receive m (log "count" (.Count m))))))
            (send p d)
            (.Add d "extra" 2)
            (await (wait-exit p))
            (log "sender" (.Count d))
            """);
        Assert.Equal(["count 1", "sender 2"], Log);
    }

    [Fact]
    public async Task AHashSetThatIsChangedAfterItWasSentIsReceivedAsItWas()
    {
        await Run("""
            (define s (mutable-set 1 2))
            (define p (spawn (async-lambda () (receive m (log "count" (.Count m))))))
            (send p s)
            (.Add s 3)
            (await (wait-exit p))
            """);
        Assert.Equal(["count 2"], Log);
    }

    [Fact]
    public async Task ACollectionInsideAListIsCopiedToo()
    {
        await Run("""
            (define d (mutable-dict (:a 1)))
            (define p (spawn (async-lambda () (receive m (log "count" (.Count (second m)))))))
            (send p (list :data d))
            (.Add d "extra" 2)
            (await (wait-exit p))
            """);
        Assert.Equal(["count 1"], Log);
    }

    [Fact]
    public async Task ACollectionInsideACollectionIsCopiedToo()
    {
        await Run("""
            (define inner (mutable-set 1))
            (define outer (mutable-dict (:k inner)))
            (define p (spawn (async-lambda () (receive m (log "count" (.Count (get m :k)))))))
            (send p outer)
            (.Add inner 2)
            (await (wait-exit p))
            """);
        Assert.Equal(["count 1"], Log);
    }

    [Fact]
    public async Task ACollectionInsideAMapIsCopiedToo()
    {
        await Run("""
            (define d (mutable-dict (:a 1)))
            (define p (spawn (async-lambda () (receive m (log "count" (.Count (get m :d)))))))
            (send p {:d d})
            (.Add d "extra" 2)
            (await (wait-exit p))
            """);
        Assert.Equal(["count 1"], Log);
    }

    [Fact]
    public async Task ACollectionInsideASetOrAVectorIsCopiedToo()
    {
        await Run("""
            (define a (mutable-set 1))
            (define b (mutable-set 1))
            (define c (mutable-set 1))
            (define p (spawn (async-lambda ()
                      (receive m (log "count" (.Count (first (first m))) (.Count (first (second m)))
                                      (.Count (first (map identity (first (rest (rest m)))))))))))
            (send p (list #{a} #(b) #{c}))
            (.Add a 2)
            (.Add b 2)
            (.Add c 2)
            (await (wait-exit p))
            """);
        Assert.Equal(["count 1 1 1"], Log);
    }

    [Fact]
    public async Task AnAtomIsSharedNotCopied()
    {
        await Run("""
            (define a (atom 1))
            (define p (spawn (async-lambda () (receive m (do (swap! m inc) (log "done"))))))
            (send p a)
            (await (wait-exit p))
            (log (deref a))
            """);
        Assert.Equal(["done", "2"], Log);
    }

    [Fact]
    public async Task AValueThatCannotBeChangedIsNotCopied()
    {
        var list = await Run("""
            (define l (list 1 2 3))
            (define seen nil)
            (define p (spawn (async-lambda () (receive m (set! seen (same? m l))))))
            (send p l)
            (await (wait-exit p))
            seen
            """);
        Assert.Equal("true", list);
    }

    [Fact]
    public async Task AnyOtherDotNetObjectIsSentAsItIs()
    {
        await Run("""
            (define sb (new System.Text.StringBuilder))
            (define p (spawn (async-lambda () (receive m (do (.Append m "x") nil)))))
            (send p sb)
            (await (wait-exit p))
            (log (.ToString sb))
            """);
        Assert.Equal(["x"], Log);
    }
}
