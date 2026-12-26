using System.Collections.Concurrent;
using Lispish;

namespace Lispish.Tests;

/// <summary>What is built on processes: the registry of names, servers that are called, and supervisors.</summary>
public class ActorTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 1 };
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentQueue<Exception> _crashes = new();

    public ActorTests()
    {
        _evaluator.Define("log", args =>
        {
            _log.Enqueue(string.Join(" ", args.Select(a => a is StringValue s ? s.Value : a.ToSyntax())));
            return NilValue.Instance;
        });
        _evaluator.ProcessCrashed = (_, error) => _crashes.Enqueue(error);
        // A task that is done when the log has that many lines, so that a test waits for what happened and not for a time.
        _evaluator.Define("log-count", args => Evaluator.FromDotNet(Task.Run(async () =>
        {
            var count = (int)((IntValue)args[0]).Value;
            while (_log.Count < count) await Task.Delay(2);
        })));
    }

    public void Dispose() => _evaluator.StopProcesses();

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    private string[] Log => [.. _log];

    // ---- registry

    [Fact]
    public async Task ANameFindsTheProcessItWasGiven() =>
        Assert.Equal("true", await Run("""
            (def p (spawn (fn-async [] (receive :never nil))))
            (register :db p)
            (equals (whereis :db) p)
            """));

    [Fact]
    public async Task AnUnknownNameIsNil() =>
        Assert.Equal("nil", await Run("(whereis :nobody)"));

    [Fact]
    public async Task AMessageCanBeSentToAName()
    {
        await Run("""
            (def p (spawn (fn-async [] (receive m (log "got" m)))))
            (register :db p)
            (send :db :hello)
            (await (wait-exit p))
            """);
        Assert.Equal(["got :hello"], Log);
    }

    [Fact]
    public async Task ANameIsFreeAgainWhenItsProcessEnds() =>
        Assert.Equal("nil", await Run("""
            (def p (spawn (fn-async [] (receive :go nil))))
            (register :db p)
            (send p :go)
            (await (wait-exit p))
            (whereis :db)
            """));

    [Fact]
    public async Task ANameThatIsTakenCannotBeGivenAgain()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (def a (spawn (fn-async [] (receive :never nil))))
            (def b (spawn (fn-async [] (receive :never nil))))
            (register :db a)
            (register :db b)
            """));
        Assert.Contains("already registered", error.Message);
    }

    [Fact]
    public async Task AProcessThatHasEndedCannotBeGivenAName()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (def p (spawn (fn-async [] nil)))
            (await (wait-exit p))
            (register :db p)
            """));
        Assert.Contains("not alive", error.Message);
    }

    [Fact]
    public async Task AProcessCanBeGivenOnlyOneName()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (def p (spawn (fn-async [] (receive :never nil))))
            (register :one p)
            (register :two p)
            """));
        Assert.Contains("already has a name", error.Message);
    }

    [Fact]
    public async Task UnregisterFreesTheName() =>
        Assert.Equal("nil", await Run("""
            (def p (spawn (fn-async [] (receive :never nil))))
            (register :db p)
            (unregister :db)
            (whereis :db)
            """));

    [Fact]
    public async Task RegisteredListsTheNames() =>
        Assert.Equal("(:a :b)", await Run("""
            (def p (spawn (fn-async [] (receive :never nil))))
            (def q (spawn (fn-async [] (receive :never nil))))
            (register :b q)
            (register :a p)
            (registered)
            """));

    [Fact]
    public async Task SendingToANameThatIsNotRegisteredDoesNothing() =>
        Assert.Equal(":hello", await Run("(send :nobody :hello)"));

    // ---- servers

    private const string Counter = """
        (defserver counter
          (init [n] n)
          (call :get state (reply state state))
          (call (list :add k) state (reply :ok (+ state k)))
          (call :slow state (noreply state))
          (call :later state (do (await (System.Threading.Tasks.Task:Delay 5)) (reply :done state)))
          (call :stop state (stop-server :normal :bye state))
          (call :fail state (throw (new System.InvalidOperationException "broke")))
          (tell :reset state (noreply 0))
          (tell (list :set n) state (noreply n))
          (info :tick state (noreply (+ state 1))))
        """;

    private async Task InProcess(string body)
    {
        await Run(Counter + $$"""
            (def me (spawn (fn-async [] {{body}})))
            (await (wait-exit me))
            """);
    }

    [Fact]
    public async Task ACallGetsTheReplyAndTheStateIsKept()
    {
        await InProcess("""
            (let [c (spawn counter 5)]
              (log (await (call c :get)))
              (log (await (call c (list :add 3))))
              (log (await (call c :get))))
            """);
        Assert.Equal(["5", ":ok", "8"], Log);
    }

    [Fact]
    public async Task ATellChangesTheStateAndGivesNoReply()
    {
        await InProcess("""
            (let [c (spawn counter 5)]
              (log (tell c :reset))
              (log (await (call c :get)))
              (tell c (list :set 9))
              (log (await (call c :get))))
            """);
        Assert.Equal([":ok", "0", "9"], Log);
    }

    [Fact]
    public async Task AnyOtherMessageIsInfo()
    {
        await InProcess("""
            (let [c (spawn counter 0)]
              (send c :tick)
              (send c :tick)
              (send c :unknown)
              (log (await (call c :get))))
            """);
        Assert.Equal(["2"], Log);
    }

    [Fact]
    public async Task AHandlerCanAwait()
    {
        await InProcess("""
            (let [c (spawn counter 1)]
              (log (await (call c :later))))
            """);
        Assert.Equal([":done"], Log);
    }

    [Fact]
    public async Task ACallThatIsNotRepliedToTimesOut()
    {
        await InProcess("""
            (let [c (spawn counter 1)]
              (log (try (await (call c :slow 30)) (catch System.TimeoutException e "timed out"))))
            """);
        Assert.Equal(["timed out"], Log);
    }

    [Fact]
    public async Task ACallToAServerThatCrashesIsAnErrorForTheCaller()
    {
        await InProcess("""
            (let [c (spawn counter 1)]
              (log (try (await (call c :fail)) (catch System.InvalidOperationException e "server ended"))))
            """);
        Assert.Equal(["server ended"], Log);
    }

    [Fact]
    public async Task ACallToAServerThatHasEndedIsAnError()
    {
        await InProcess("""
            (let [c (spawn counter 1)]
              (await (wait-exit (spawn (fn-async [] nil))))
              (exit c :kill)
              (await (wait-exit c))
              (log (try (await (call c :get)) (catch System.InvalidOperationException e "no server"))))
            """);
        Assert.Equal(["no server"], Log);
    }

    [Fact]
    public async Task AServerThatStopsRepliesFirstAndEndsWithTheReason()
    {
        await InProcess("""
            (let [c (spawn counter 1)]
              (log (await (call c :stop)))
              (log (await (wait-exit c))))
            """);
        Assert.Equal([":bye", ":normal"], Log);
    }

    [Fact]
    public async Task AServerIsCalledByItsName()
    {
        await InProcess("""
            (let [c (spawn counter 7)]
              (register :counter c)
              (log (await (call :counter :get)))
              (tell :counter :reset)
              (log (await (call :counter :get))))
            """);
        Assert.Equal(["7", "0"], Log);
    }

    [Fact]
    public async Task AServerThatReceivesARequestNoClauseFitsCrashes()
    {
        await InProcess("""
            (let [c (spawn counter 1)]
              (log (try (await (call c :unheard-of)) (catch System.InvalidOperationException e "crashed")))
              (log (process-alive? c)))
            """);
        Assert.Equal(["crashed", "false"], Log);
    }

    [Fact]
    public async Task ManyClientsCallOneServer()
    {
        await Run(Counter + """
            (defn-async wait-downs [n]
              (if (> n 0)
                  (do (receive (list :down a b c) nil)
                      (await (wait-downs (- n 1))))))
            (def me (spawn (fn-async []
                             (let [c (spawn counter 0)]
                               (doseq [i (range 0 100)]
                                 (spawn-monitor (fn-async [] (await (call c (list :add 1))))))
                               (await (wait-downs 100))
                               (log (await (call c :get))))))) 
            (await (wait-exit me))
            """);
        Assert.Equal(["100"], Log);
    }

    // ---- supervisors

    private const string Workers = """
        (defn-async worker [name] (log "start" name) (receive :never nil))
        (defn-async quitter [name] (log "start" name) (receive :go nil))
        (def result nil)
        (defn-async children-of [sup]
          (let [p (spawn (fn-async [] (set! result (await (call sup :which-children)))))]
            (await (wait-exit p))
            result))
        (defn pid-of [kids id] (second (first (filter (fn [k] (equals (first k) id)) kids))))
        """;

    [Fact]
    public async Task ChildrenAreStartedInOrderAndLinkedToTheSupervisor()
    {
        await Run(Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :a worker :a) (child :b worker :b))))
            (await (log-count 2))
            """);
        Assert.Equal(["start :a", "start :b"], Log);
    }

    // The limits are only compared with, so any number that makes sense will do.
    [Theory]
    [InlineData(":per 5000.0")]
    [InlineData(":per (/ 10000 3)")]
    [InlineData(":max-restarts 3.0")]
    public async Task ASupervisorsLimitsNeedNotBeWholeNumbers(string options)
    {
        await Run(Workers + $"""
            (def sup (spawn supervisor :one-for-one (list (child :a worker :a)) {options}))
            (await (log-count 1))
            """);
        Assert.Equal(["start :a"], Log);
    }

    [Fact]
    public async Task AChildsFunctionMayBeAGenericOne()
    {
        await Run(Workers + """
            (defgeneric start [name])
            (defmethod start [name] (log "generic" name))
            (def sup (spawn supervisor :one-for-one (list (temporary (child :g start :g)))))
            (await (log-count 1))
            """);
        Assert.Equal(["generic :g"], Log);
    }

    [Fact]
    public async Task WhichChildrenGivesTheIdsAndPids()
    {
        var kids = await Run(Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :a worker :a) (child :b worker :b))))
            (await (log-count 2))
            (map (fn [k] (list (first k) (pid? (second k)))) (await (children-of sup)))
            """);
        Assert.Equal("((:a true) (:b true))", kids);
    }

    [Fact]
    public async Task OneForOneRestartsOnlyTheChildThatEnded()
    {
        await Run(Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :a worker :a) (child :b worker :b))))
            (await (log-count 2))
            (def before (await (children-of sup)))
            (exit (pid-of before :a) :boom)
            (await (log-count 3))
            (def after (await (children-of sup)))
            (log (equals (pid-of before :a) (pid-of after :a)) (equals (pid-of before :b) (pid-of after :b)))
            """);
        Assert.Equal(["start :a", "start :b", "start :a", "false true"], Log);
    }

    [Fact]
    public async Task OneForAllRestartsEveryChild()
    {
        await Run(Workers + """
            (def sup (spawn supervisor :one-for-all (list (child :a worker :a) (child :b worker :b))))
            (await (log-count 2))
            (def before (await (children-of sup)))
            (exit (pid-of before :a) :boom)
            (await (log-count 4))
            """);
        Assert.Equal(["start :a", "start :b", "start :a", "start :b"], Log);
    }

    [Fact]
    public async Task OneForAllEndsTheOthersBeforeItRestartsThem()
    {
        var reason = await Run(Workers + """
            (def sup (spawn supervisor :one-for-all (list (child :a worker :a) (child :b worker :b))))
            (await (log-count 2))
            (def before (await (children-of sup)))
            (exit (pid-of before :a) :boom)
            (await (log-count 4))
            (await (wait-exit (pid-of before :b)))
            """);
        Assert.Equal(":shutdown", reason);
    }

    [Fact]
    public async Task OneForAllKeepsTheChildrenInTheOrderTheyWereStarted()
    {
        await Run(Workers + """
            (def sup (spawn supervisor :one-for-all (list (child :a worker :a) (child :b worker :b) (child :c worker :c))))
            (await (log-count 3))
            (def before (await (children-of sup)))
            (exit (pid-of before :b) :boom)
            (await (log-count 6))
            (defn-async ids [] (map first (await (call sup :which-children))))
            (def asker (spawn (fn-async [] (log (await (ids))))))
            (await (wait-exit asker))
            """);
        Assert.Equal(["start :a", "start :b", "start :c", "start :a", "start :b", "start :c", "(:a :b :c)"], Log);
    }

    [Fact]
    public async Task RestForOneRestartsTheChildThatEndedAndThoseStartedAfterIt()
    {
        await Run(Workers + """
            (def sup (spawn supervisor :rest-for-one
                            (list (child :a worker :a) (child :b worker :b) (child :c worker :c))))
            (await (log-count 3))
            (def before (await (children-of sup)))
            (exit (pid-of before :b) :boom)
            (await (log-count 5))
            (def after (await (children-of sup)))
            (log (equals (pid-of before :a) (pid-of after :a)))
            """);
        Assert.Equal(["start :a", "start :b", "start :c", "start :b", "start :c", "true"], Log);
    }

    [Fact]
    public async Task APermanentChildIsRestartedEvenWhenItEndsNormally()
    {
        await Run(Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :a quitter :a))))
            (await (log-count 1))
            (send (pid-of (await (children-of sup)) :a) :go)
            (await (log-count 2))
            """);
        Assert.Equal(["start :a", "start :a"], Log);
    }

    [Fact]
    public async Task ATransientChildIsNotRestartedWhenItEndsNormally()
    {
        var kids = await Run(Workers + """
            (def sup (spawn supervisor :one-for-one
                            (list (transient (child :a quitter :a)) (child :b worker :b))))
            (await (log-count 2))
            (def pid (pid-of (await (children-of sup)) :a))
            (send pid :go)
            (await (wait-exit pid))
            (map first (await (children-of sup)))
            """);
        Assert.Equal("(:b)", kids);
        Assert.Equal(["start :a", "start :b"], Log);
    }

    [Fact]
    public async Task ATransientChildIsRestartedWhenItCrashes()
    {
        await Run(Workers + """
            (def sup (spawn supervisor :one-for-one (list (transient (child :a worker :a)))))
            (await (log-count 1))
            (exit (pid-of (await (children-of sup)) :a) :boom)
            (await (log-count 2))
            """);
        Assert.Equal(["start :a", "start :a"], Log);
    }

    [Fact]
    public async Task ATemporaryChildIsNeverRestarted()
    {
        var kids = await Run(Workers + """
            (def sup (spawn supervisor :one-for-one
                            (list (temporary (child :a worker :a)) (child :b worker :b))))
            (await (log-count 2))
            (def pid (pid-of (await (children-of sup)) :a))
            (exit pid :boom)
            (await (wait-exit pid))
            (map first (await (children-of sup)))
            """);
        Assert.Equal("(:b)", kids);
        Assert.Equal(["start :a", "start :b"], Log);
    }

    [Fact]
    public async Task TooManyRestartsEndTheSupervisorAndItsChildren()
    {
        var reason = await Run(Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :a worker :a)) :max-restarts 2 :per 10000))
            (await (log-count 1))
            (defn-async kill-and-wait [n]
              (let [kids (await (children-of sup))]
                (exit (pid-of kids :a) :boom)
                (await (log-count n))))
            (await (kill-and-wait 2))
            (await (kill-and-wait 3))
            (def last-child (pid-of (await (children-of sup)) :a))
            (exit last-child :boom)
            (await (wait-exit last-child))
            (await (wait-exit sup))
            """);
        Assert.Equal(":shutdown", reason);
        Assert.Equal(3, Log.Length);
    }

    [Fact]
    public async Task RestartsOlderThanThePeriodDoNotCount()
    {
        await Run(Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :a worker :a)) :max-restarts 1 :per 50))
            (await (log-count 1))
            (defn-async kill-and-wait [n]
              (let [kids (await (children-of sup))]
                (exit (pid-of kids :a) :boom)
                (await (log-count n))
                (await (System.Threading.Tasks.Task:Delay 120))))
            (await (kill-and-wait 2))
            (await (kill-and-wait 3))
            (await (kill-and-wait 4))
            """);
        Assert.Equal(4, Log.Length);
    }

    [Fact]
    public async Task ASupervisorThatIsToldToShutDownEndsItsChildrenWithTheReason()
    {
        var reason = await Run(Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :a worker :a) (child :b worker :b))))
            (await (log-count 2))
            (def kids (await (children-of sup)))
            (exit sup :shutdown)
            (await (wait-exit sup))
            (list (await (wait-exit (pid-of kids :a))) (await (wait-exit (pid-of kids :b))))
            """);
        Assert.Equal("(:shutdown :shutdown)", reason);
    }

    [Fact]
    public async Task ASupervisorCanSuperviseASupervisor()
    {
        await Run(Workers + """
            (defn-async inner [] (await (supervisor :one-for-one (list (child :a worker :a)))))
            (def outer (spawn supervisor :one-for-one (list (child :inner inner))))
            (await (log-count 1))
            (def inner-pid (pid-of (await (children-of outer)) :inner))
            (def a (pid-of (await (children-of inner-pid)) :a))
            (exit inner-pid :boom)
            (await (log-count 2))
            """);
        Assert.Equal(["start :a", "start :a"], Log);
    }

    [Fact]
    public async Task AServerThatCrashesIsRestartedByItsSupervisor()
    {
        await Run(Counter + Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :counter counter 10))))
            (def answer nil)
            (defn-async ask []
              (let [p (spawn (fn-async [] (set! answer (await (call (pid-of (await (children-of sup)) :counter) :get)))))]
                (await (wait-exit p))
                answer))
            (log (await (ask)))
            (exit (pid-of (await (children-of sup)) :counter) :boom)
            (await (System.Threading.Tasks.Task:Delay 100))
            (log (await (ask)))
            """);
        Assert.Equal(["10", "10"], Log);
    }

    // ---- introspection

    [Fact]
    public async Task ProcessesListsThoseThatAreAlive() =>
        Assert.Equal("(true nil)", await Run("""
            (def a (spawn (fn-async [] (receive :never nil))))
            (def b (spawn (fn-async [] nil)))
            (await (wait-exit b))
            (list (some (fn [p] (equals p a)) (processes))
                  (some (fn [p] (equals p b)) (processes)))
            """));

    [Fact]
    public async Task AProcessThatWaitsIsWaiting() =>
        Assert.Equal("(:waiting nil true)", await Run("""
            (def p (spawn (fn-async [] (receive :never nil))))
            (await (System.Threading.Tasks.Task:Delay 30))
            (def info (await (process-info p)))
            (list (get info :status) (get info :reason) (equals (get info :pid) p))
            """));

    [Fact]
    public async Task AProcessThatHasEndedSaysSoAndWhy() =>
        Assert.Equal("(:exited :done)", await Run("""
            (def p (spawn (fn-async [] (exit :done))))
            (await (wait-exit p))
            (def info (await (process-info p)))
            (list (get info :status) (get info :reason))
            """));

    [Fact]
    public async Task AProcessThatIsRunningSaysSo() =>
        Assert.Equal(":running", await Run("""
            (def seen nil)
            (def p (spawn (fn-async [] (set! seen (get (await (process-info (self))) :status)))))
            (await (wait-exit p))
            seen
            """));

    [Fact]
    public async Task InfoHasTheNameTheLinksAndWhoWatches()
    {
        await Run("""
            (def child (spawn (fn-async [] (receive :never nil))))
            (def p (spawn (fn-async []
                            (link child)
                            (monitor child)
                            (trap-exit true)
                            (receive :never nil))))
            (register :worker p)
            (await (System.Threading.Tasks.Task:Delay 30))
            (def info (await (process-info p)))
            (def childinfo (await (process-info child)))
            (log (get info :name) (get info :trap-exit) (equals (first (get info :links)) child)
                 (count (get info :monitoring)) (equals (first (get childinfo :links)) p)
                 (count (get childinfo :monitored-by)))
            """);
        Assert.Equal([":worker true true 1 true 1"], Log);
    }

    [Fact]
    public async Task InfoSaysHowManyMessagesAreWaitingAndWhatTheyAre()
    {
        await Run("""
            (def p (spawn (fn-async [] (receive :go nil))))
            (send p :a)
            (send p (list :b 2))
            (await (System.Threading.Tasks.Task:Delay 30))
            (def info (await (process-info p)))
            (log (get info :mailbox-length) (await (process-mailbox p)))
            """);
        Assert.Equal(["2 (:a (:b 2))"], Log);
    }

    [Fact]
    public async Task InfoCountsReductions() =>
        Assert.Equal("true", await Run("""
            (defn-async spin [n] (if (> n 0) (await (spin (- n 1))) :done))
            (def p (spawn spin 10000))
            (await (wait-exit p))
            (> (get (await (process-info p)) :reductions) 9000)
            """));

    [Fact]
    public async Task AProcessKnowsItsParent() =>
        Assert.Equal("true", await Run("""
            (def seen nil)
            (def outer (spawn (fn-async []
                                (let [inner (spawn (fn-async [] (send (parent) (list :parent-is (parent)))))]
                                  (receive (list :parent-is who) (set! seen (equals who (self))))))))
            (await (wait-exit outer))
            seen
            """));

    [Fact]
    public async Task AProcessStartedByTheHostHasNoParent() =>
        Assert.Equal("nil", await Run("""
            (def seen :unset)
            (def p (spawn (fn-async [] (set! seen (parent)))))
            (await (wait-exit p))
            seen
            """));

    private const string Guarded = """
        (defserver gate
          (init [limit] limit)
          (call (list :take n) limit :when (> n limit) (reply :too-many limit))
          (call (list :take n) limit (reply n (- limit n)))
          (call :open limit :when (pos? limit) (reply :open limit))
          (tell (list :set n) limit :when (> n limit) (noreply n))
          (tell (list :set n) limit (do (log "ignored" n) (noreply limit)))
          (info (list :add n) limit :when (pos? n) (noreply (+ limit n)))
          (info (list :add n) limit (do (log "not positive" n) (noreply limit))))
        """;

    private async Task WithGate(string body)
    {
        await Run(Guarded + $$"""
            (def me (spawn (fn-async [] (let [g (spawn gate 5)] {{body}}))))
            (await (wait-exit me))
            """);
    }

    [Fact]
    public async Task ACallGuardSeesThePatternAndTheStateAndAFalseOneGoesOn()
    {
        await WithGate("""
            (log (await (call g (list :take 9))))
            (log (await (call g (list :take 2))))
            (log (await (call g (list :take 4))))
            """);
        Assert.Equal([":too-many", "2", ":too-many"], Log);
    }

    [Fact]
    public async Task ATellGuardThatIsFalseGoesOnToTheNextClause()
    {
        await WithGate("(tell g (list :set 8)) (tell g (list :set 3)) (log (await (call g :open)))");
        Assert.Equal(["ignored 3", ":open"], Log);
    }

    [Fact]
    public async Task AnInfoGuardThatIsFalseGoesOnToTheNextClause()
    {
        await WithGate("(send g (list :add 1)) (send g (list :add -1)) (log (await (call g (list :take 6))))");
        Assert.Equal(["not positive -1", "6"], Log);
    }

    [Fact]
    public async Task ACallThatNoGuardLetsInCrashesTheServer()
    {
        await WithGate("""
            (await (call g (list :take 5)))
            (try (await (call g :open)) (catch System.Exception e (log "failed")))
            """);
        Assert.Equal(["failed"], Log);
        Assert.Contains(_crashes, e => e.Message.Contains("no call clause fits :open"));
    }

    [Theory]
    [InlineData("(call x state :when (await (System.Threading.Tasks.Task:FromResult true)) (reply 1 state))",
        "a call clause's guard cannot await")]
    [InlineData("(tell x state :when true)", "a tell clause with :when needs a test and a body")]
    [InlineData("(info x :when true state (noreply state))", "write :when after the state name")]
    [InlineData("(terminate reason state :when true (log reason))", "a terminate clause cannot have a :when guard")]
    public async Task AGuardThatCannotBeUsedSaysWhy(string clause, string message)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run($"(defserver guarded (init [] 1) {clause})"));
        Assert.Contains($"defserver: {message}", error.Message);
    }

    // ---- terminate

    private const string Db = """
        (defserver db
          (init [n] n)
          (call :get state (reply state state))
          (call :quit state (stop-server :normal :bye state))
          (call :fail state (throw (new System.InvalidOperationException "broke")))
          (info (list :exit from reason) state (do (log "info exit" reason) (noreply state)))
          (terminate reason state
            (await (System.Threading.Tasks.Task:Delay 1))
            (log "terminate" reason state)))
        """;

    [Fact]
    public async Task TerminateRunsWhenAServerStopsAndItEndsWithTheReason()
    {
        var reason = await Run(Db + Workers + """
            (def d (spawn db 5))
            (def me (spawn (fn-async [] (log (await (call d :quit))))))
            (await (wait-exit me))
            (await (wait-exit d))
            """);
        Assert.Equal(":normal", reason);
        Assert.Equal([":bye", "terminate :normal 5"], Log.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TerminateRunsWhenTheSupervisorShutsTheServerDown()
    {
        await Run(Db + Workers + """
            (def sup (spawn supervisor :one-for-one (list (child :db db 7))))
            (await (System.Threading.Tasks.Task:Delay 50))
            (exit sup :shutdown)
            (await (wait-exit sup))
            """);
        Assert.Equal(["terminate :shutdown 7"], Log);
    }

    [Fact]
    public async Task TerminateRunsWhenAClauseCrashesAndTheServerStillCrashes()
    {
        var reason = await Run(Db + Workers + """
            (def d (spawn db 3))
            (def me (spawn (fn-async []
                             (try (await (call d :fail)) (catch System.InvalidOperationException e nil)))))
            (await (wait-exit me))
            (await (wait-exit d))
            """);
        Assert.StartsWith("(:error \"broke", reason);
        Assert.Single(Log);
        Assert.StartsWith("terminate (:error \"broke", Log[0]);
        Assert.EndsWith(" 3", Log[0]);
    }

    [Fact]
    public async Task TerminateRunsWhenAClauseGivesSomethingThatIsNotAResult()
    {
        var reason = await Run("""
            (defserver s (init [] 3) (tell :go state 5) (terminate reason state (log "terminate" state)))
            (def p (spawn s))
            (tell p :go)
            (await (wait-exit p))
            """);
        Assert.Contains("a clause must give", reason);
        Assert.Equal(["terminate 3"], Log);
    }

    [Fact]
    public async Task AServerWithoutTerminateDoesNotTrapExits() =>
        Assert.Equal("false", await Run(Counter + """
            (def c (spawn counter 1))
            (await (System.Threading.Tasks.Task:Delay 30))
            (get (await (process-info c)) :trap-exit)
            """));

    [Fact]
    public async Task AServerWithTerminateTrapsExitsAndTakesThoseOfOthersAsInfo()
    {
        await Run(Db + Workers + """
            (def d (spawn db 1))
            (def p (spawn (fn-async [] (link d) (exit :gone))))
            (await (wait-exit p))
            (await (log-count 1))
            (log (process-alive? d))
            """);
        Assert.Equal(["info exit :gone", "true"], Log);
    }

    // ---- groups

    private const string Waiting = "(defn-async waiter [] (receive :go nil))";

    [Fact]
    public async Task AProcessCanJoinAGroupAndTheGroupListsItsMembersInOrder() =>
        Assert.Equal("(true true)", await Run(Waiting + """
            (def a (spawn waiter))
            (def b (spawn waiter))
            (group-join :workers b)
            (group-join :workers a)
            (def members (group-members :workers))
            (list (equals (first members) a) (equals (second members) b))
            """));

    [Fact]
    public async Task AProcessThatJoinsWithoutAPidJoinsItself()
    {
        await Run(Waiting + """
            (def p (spawn (fn-async []
                            (group-join :g)
                            (receive :go (log (equals (first (group-members :g)) (self)))))))
            (await (log-count 0))
            (await (System.Threading.Tasks.Task:Delay 30))
            (send p :go)
            (await (wait-exit p))
            """);
        Assert.Equal(["true"], Log);
    }

    [Fact]
    public async Task JoiningTwiceIsOneMembership() =>
        Assert.Equal("1", await Run(Waiting + """
            (def a (spawn waiter))
            (group-join :g a)
            (group-join :g a)
            (count (group-members :g))
            """));

    [Fact]
    public async Task LeavingTakesAProcessOutOfTheGroup() =>
        Assert.Equal("0", await Run(Waiting + """
            (def a (spawn waiter))
            (group-join :g a)
            (group-leave :g a)
            (count (group-members :g))
            """));

    [Fact]
    public async Task AProcessThatEndsLeavesItsGroups() =>
        Assert.Equal("(0 0)", await Run(Waiting + """
            (def a (spawn waiter))
            (group-join :one a)
            (group-join :two a)
            (send a :go)
            (await (wait-exit a))
            (list (count (group-members :one)) (count (group-members :two)))
            """));

    [Fact]
    public async Task AGroupThatHasNoMembersIsNotListed() =>
        Assert.Equal("((:one) ())", await Run(Waiting + """
            (def a (spawn waiter))
            (def b (spawn waiter))
            (group-join :one a)
            (group-join :two b)
            (send b :go)
            (await (wait-exit b))
            (list (groups) (group-members :nobody))
            """));

    [Fact]
    public async Task ASendToAGroupReachesEveryMemberAndSaysHowMany()
    {
        var sent = await Run("""
            (defn-async listener [name] (receive m (log name m)))
            (def a (spawn listener :a))
            (def b (spawn listener :b))
            (def c (spawn listener :c))
            (group-join :all a)
            (group-join :all b)
            (def count (group-send :all :hello))
            (await (wait-exit a))
            (await (wait-exit b))
            count
            """);
        Assert.Equal("2", sent);
        Assert.Equal([":a :hello", ":b :hello"], Log.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task EachMemberOfAGroupGetsItsOwnCopyOfWhatIsChangeable()
    {
        await Run("""
            (defn-async listener [] (receive m (log (.Count m))))
            (def a (spawn listener))
            (def b (spawn listener))
            (group-join :all a)
            (group-join :all b)
            (def d (mutable-dict (:x 1)))
            (group-send :all d)
            (.Add d "y" 2)
            (await (wait-exit a))
            (await (wait-exit b))
            """);
        Assert.Equal(["1", "1"], Log);
    }

    [Fact]
    public async Task ASendToAGroupWithNoMembersGivesZero() =>
        Assert.Equal("0", await Run("(group-send :nobody :hello)"));

    [Fact]
    public async Task ADeadProcessCannotJoinAGroup()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (def p (spawn (fn-async [] nil)))
            (await (wait-exit p))
            (group-join :g p)
            """));
        Assert.Contains("not alive", error.Message);
    }
}
