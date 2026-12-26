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
        Assert.Equal("true", await Run("(pid? (spawn (fn-async [] nil)))"));

    [Fact]
    public async Task APidIsNotAnythingElse() =>
        Assert.Equal("false", await Run("(pid? :a)"));

    [Fact]
    public async Task APidIsAType() =>
        Assert.Equal("(:a-pid :other)", await Run("""
            (defgeneric describe [x])
            (defmethod describe [(x pid)] :a-pid)
            (defmethod describe [x] :other)
            (list (describe (spawn (fn-async [] nil))) (describe 1))
            """));

    [Fact]
    public async Task SpawnRunsTheFunctionWithTheArguments()
    {
        await Run("""
            (def p (spawn (fn-async [a b] (log "sum" (+ a b))) 3 4))
            (await (wait-exit p))
            """);
        Assert.Equal(["sum 7"], Log);
    }

    [Fact]
    public async Task SpawnRunsAFunctionThatIsNotAsync()
    {
        await Run("""
            (def p (spawn (fn [] (log "plain"))))
            (await (wait-exit p))
            """);
        Assert.Equal(["plain"], Log);
    }

    [Fact]
    public async Task APidShowsItsNumber()
    {
        var shown = await Run("(str (spawn (fn-async [] nil)))");
        Assert.Matches(@"^""#<pid \d+>""$", shown);
    }

    [Fact]
    public async Task EachPidIsDifferentAndEqualsItself() =>
        Assert.Equal("(false true)", await Run("""
            (let [a (spawn (fn-async [] nil)) b (spawn (fn-async [] nil))]
              (list (equals a b) (equals a a)))
            """));

    // ---- exit

    [Fact]
    public async Task AProcessThatReturnsExitsNormally() =>
        Assert.Equal(":normal", await Run("""
            (def p (spawn (fn-async [] 42)))
            (await (wait-exit p))
            """));

    [Fact]
    public async Task AProcessThatReturnsATaskLastsAsLongAsTheTask()
    {
        await Run("""
            (def p (spawn (fn-async [] (log "started") (gate))))
            (await (logged "started"))
            """);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal("true", await Run("(process-alive? p)"));
        Assert.Equal("(false :normal)", await Run("""
            (open-gate)
            (def reason (await (wait-exit p)))
            (list (process-alive? p) reason)
            """));
    }

    [Fact]
    public async Task ExitReasonIsNilWhileTheProcessIsAlive() =>
        Assert.Equal("(nil true :normal false)", await Run("""
            (def p (spawn (fn-async [] (receive :go nil))))
            (def before (exit-reason p))
            (def alive (process-alive? p))
            (send p :go)
            (def reason (await (wait-exit p)))
            (list before alive reason (process-alive? p))
            """));

    [Fact]
    public async Task WaitingForAProcessThatHasExitedGivesItsReason() =>
        Assert.Equal(":normal", await Run("""
            (def p (spawn (fn-async [] nil)))
            (await (wait-exit p))
            (await (wait-exit p))
            """));

    [Fact]
    public async Task AProcessThatThrowsExitsWithTheError()
    {
        var reason = await Run("""
            (def p (spawn (fn-async [] (throw (new System.InvalidOperationException "boom")))))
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
            (def bad (spawn (fn-async [] (throw (new System.InvalidOperationException "boom")))))
            (def good (spawn (fn-async [] (log "still here"))))
            (await (wait-exit bad))
            (await (wait-exit good))
            """);
        Assert.Equal(["still here"], Log);
    }

    // ---- self

    [Fact]
    public async Task SelfIsThePidSpawnGave() =>
        Assert.Equal("true", await Run("""
            (def seen nil)
            (def p (spawn (fn-async [] (set! seen (self)))))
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
            (def p (spawn (fn-async [] (receive :hello (log "got hello")))))
            (send p :hello)
            (await (wait-exit p))
            """);
        Assert.Equal(["got hello"], Log);
    }

    [Fact]
    public async Task SendGivesTheMessage() =>
        Assert.Equal(":hello", await Run("(send (spawn (fn-async [] nil)) :hello)"));

    [Fact]
    public async Task AMessageSentBeforeTheReceiverIsWaitingIsKept()
    {
        await Run("""
            (def p (spawn (fn-async [] (receive :a (log "a")) (receive :b (log "b")))))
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
            (def p (spawn (fn-async []
                            (dotimes [i 5] (receive (long n) (log "n" n))))))
            (dotimes [i 5] (send p i))
            (await (wait-exit p))
            """);
        Assert.Equal(["n 0", "n 1", "n 2", "n 3", "n 4"], Log);
    }

    [Fact]
    public async Task ReceiveGivesTheValueOfTheClause() =>
        Assert.Equal("7", await Run("""
            (def out nil)
            (def p (spawn (fn-async [] (set! out (receive (long n) (+ n 1))))))
            (send p 6)
            (await (wait-exit p))
            out
            """));

    [Fact]
    public async Task APatternNamesWhatItBindsInAMessage()
    {
        await Run("""
            (def p (spawn (fn-async []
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
            (def p (spawn (fn-async []
                            (dotimes [i 2]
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
            (def p (spawn (fn-async [] (receive :a (log "a") :else (log "other")))))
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
            (def p (spawn (fn-async [] (receive :b (log "b")))))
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
            (def p (spawn (fn-async []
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
            (def p (spawn (fn-async []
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
            (defn-async count-up [n]
              (receive (add k) (await (count-up (+ n k)))
                       (stop) n))
            (def p (spawn (fn-async [] (log "total" (await (count-up 0))))))
            (dotimes [i 20000] (send p (add 1)))
            (send p (stop))
            (await (wait-exit p))
            """);
        Assert.Equal(["total 20000"], Log);
    }

    [Fact]
    public async Task AServerKeepsStateInItsLoop()
    {
        await Run("""
            (defn-async server [n]
              (receive (add k) (await (server (+ n k)))
                       (total from) (do (send from (pong n)) (await (server n)))
                       (stop) nil))
            (def s (spawn server 0))
            (def client
              (spawn (fn-async []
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
            (def p (spawn (fn-async []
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
            (def p (spawn (fn-async [] (receive (after 150 nil)))))
            (await (wait-exit p))
            """);
        Assert.True(DateTime.UtcNow - started >= TimeSpan.FromMilliseconds(120));
    }

    [Fact]
    public async Task AfterZeroTakesAMessageThatIsThere()
    {
        await Run("""
            (def p (spawn (fn-async []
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
            (def p (spawn (fn-async []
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
            (def p (spawn (fn-async []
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
            (def ps (apply list (map (fn [i] (spawn (fn-async [] (receive :go (log "thread" (thread-id)))))) (range 20))))
            (doseq [p ps] (send p :go))
            (doseq [p ps] (await (wait-exit p)))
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
            (def ponger
              (spawn (fn-async []
                       (dotimes [i 1000]
                         (receive (ping from) (send from (pong i)))))))
            (def pinger
              (spawn (fn-async []
                       (dotimes [i 1000]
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
            (def done (spawn (fn-async []
                               (let [n 0]
                                 (dotimes [i 10000] (receive (pong k) (set! n (+ n 1))))
                                 (log "all" n)))))
            (def ps (apply list (map (fn [i] (spawn (fn-async [] (receive :go (send done (pong i)))))) (range 10000))))
            (doseq [p ps] (send p :go))
            (await (wait-exit done))
            10000
            """));

    [Fact]
    public async Task ASendToAProcessThatHasExitedIsDropped() =>
        Assert.Equal(":ok", await Run("""
            (def p (spawn (fn-async [] nil)))
            (await (wait-exit p))
            (send p :late)
            :ok
            """));

    [Fact]
    public async Task ReceiveInAFunctionThatIsNotAsyncSaysWhyItCannotWait()
    {
        await Run("""
            (def p (spawn (fn-async [] (try ((fn [] (receive :a nil))) (catch System.Exception e (log (.Message e)))))))
            (await (wait-exit p))
            """);
        Assert.Contains("await can only be used", Assert.Single(Log));
    }

    [Fact]
    public async Task AGuardThatThrowsLosesNoMessage()
    {
        await Run("""
            (def p (spawn (fn-async []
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
            (def p (spawn (fn-async []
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
            (def p (spawn (fn-async [] nil)))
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
            (def p (spawn (fn-async [] (receive :go nil))))
            (send p (make-weak))
            (send p :go)
            (await (wait-exit p))
            """);
        Assert.Equal(0, AliveWeak());
    }

    [Fact]
    public async Task ProcessesCanBeStartedAgainAfterStopProcesses()
    {
        await Run("(def one (spawn (fn-async [] (receive :never nil))))");
        _evaluator.StopProcesses();
        await Run("""
            (def second (spawn (fn-async [] (log "second ran"))))
            (await (wait-exit second))
            """);
        Assert.Equal(["second ran"], Log);
    }

    [Fact]
    public async Task AGuardRunsOnceForTheMessageThatIsTaken()
    {
        await Run("""
            (def p (spawn (fn-async [] (receive (long n) :when (tick) (log "got" n)))))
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
            (def me nil)
            (def p (spawn (fn-async []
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
            (def p (spawn (fn-async []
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
                (def p (spawn (fn-async [] (receive :never nil))))
                (def q (spawn (fn-async [] (receive :never nil (after 100000 nil)))))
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
            (def p (spawn (fn-async [] (receive (long x) :when (await (System.Threading.Tasks.Task:Delay 1)) nil))))
            (await (wait-exit p))
            """);
        Assert.Contains("guard", reason);
    }

    [Fact]
    public async Task AMessageThatHoldsItselfIsAnErrorAndNotAStackOverflow()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (def d (mutable-dict))
            (.Add d "self" d)
            (def p (spawn (fn-async [] (receive :never nil))))
            (send p d)
            """));
        Assert.Contains("send", error.Message);
    }

    [Fact]
    public async Task OtherDotNetCollectionsAreSentAsTheyAre()
    {
        await Run("""
            (def sorted (new System.Collections.SortedList))
            (def p (spawn (fn-async [] (receive m (log (same? m sorted))))))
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
            (defn-async spin [n] (if (> n 0) (await (spin (- n 1))) (log "spun")))
            (def a (spawn spin 200000))
            (def b (spawn (fn-async [] (log "quick"))))
            (await (wait-exit a))
            (await (wait-exit b))
            """);
        Assert.Equal(["quick", "spun"], Log);
    }

    [Fact]
    public async Task TwoProcessesThatLoopWithoutWaitingProgressTogether()
    {
        await Run("""
            (defn-async spin [name n] (if (> n 0) (await (spin name (- n 1))) (log "done" name)))
            (def a (spawn spin "a" 100000))
            (def b (spawn spin "b" 100))
            (await (wait-exit a))
            """);
        Assert.Equal(["done b", "done a"], Log);
    }

    [Fact]
    public async Task APreemptedProcessKeepsItsOwnProcess()
    {
        await Run("""
            (defn-async spin [n] (if (> n 0) (await (spin (- n 1))) (self)))
            (def p (spawn (fn-async [] (log (equals (await (spin 50000)) (self))))))
            (await (wait-exit p))
            """);
        Assert.Equal(["true"], Log);
    }

    // ---- what is sent is copied, if it can be changed

    [Fact]
    public async Task ADictThatIsChangedAfterItWasSentIsReceivedAsItWas()
    {
        await Run("""
            (def d (mutable-dict (:a 1)))
            (def p (spawn (fn-async [] (receive m (log "count" (.Count m))))))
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
            (def s (mutable-set 1 2))
            (def p (spawn (fn-async [] (receive m (log "count" (.Count m))))))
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
            (def d (mutable-dict (:a 1)))
            (def p (spawn (fn-async [] (receive m (log "count" (.Count (second m)))))))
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
            (def inner (mutable-set 1))
            (def outer (mutable-dict (:k inner)))
            (def p (spawn (fn-async [] (receive m (log "count" (.Count (get m :k)))))))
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
            (def d (mutable-dict (:a 1)))
            (def p (spawn (fn-async [] (receive m (log "count" (.Count (get m :d)))))))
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
            (def a (mutable-set 1))
            (def b (mutable-set 1))
            (def c (mutable-set 1))
            (def p (spawn (fn-async []
                   (receive m (log "count" (.Count (first (first m))) (.Count (first (second m)))
                                   (.Count (first (map identity (first (rest (rest m)))))))))))
            (send p (list #{a} [b] #{c}))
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
            (def a (atom 1))
            (def p (spawn (fn-async [] (receive m (do (swap! m inc) (log "done"))))))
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
            (def l (list 1 2 3))
            (def seen nil)
            (def p (spawn (fn-async [] (receive m (set! seen (same? m l))))))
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
            (def sb (new System.Text.StringBuilder))
            (def p (spawn (fn-async [] (receive m (do (.Append m "x") nil)))))
            (send p sb)
            (await (wait-exit p))
            (log (.ToString sb))
            """);
        Assert.Equal(["x"], Log);
    }
}
