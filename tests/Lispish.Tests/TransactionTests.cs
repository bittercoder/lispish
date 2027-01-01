using System.Runtime.ExceptionServices;
using Lispish;

namespace Lispish.Tests;

/// <summary>A tref is a value that dosync changes, several at once or not at all.</summary>
public class TransactionTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private const string Accounts = "(def a (tref 100)) (def b (tref 0)) ";

    [Theory]
    [InlineData("(deref (tref 1))", "1")]
    [InlineData("@(tref 1)", "1")]
    [InlineData("(tref? (tref 1))", "true")]
    [InlineData("(tref? (atom 1))", "false")]
    [InlineData("(tref 1)", "#<tref 1>")]
    [InlineData("(immutable? (tref 1))", "true")]
    [InlineData(Accounts + "(dosync (swap! a - 30) (swap! b + 30)) (list @a @b)", "(70 30)")]
    [InlineData(Accounts + "(dosync (reset! a 5))", "5")]
    [InlineData(Accounts + "(dosync (reset! a 5) @a)", "5")]
    [InlineData(Accounts + "(dosync (compare-and-set! a 100 1))", "true")]
    [InlineData(Accounts + "(dosync (compare-and-set! a 9 1)) @a", "100")]
    [InlineData(Accounts + "(dosync (dosync (swap! a inc)) (swap! a inc)) @a", "102")]
    [InlineData(Accounts + "(try (dosync (swap! a inc) (throw (new System.Exception \"no\"))) (catch System.Exception e nil)) @a", "100")]
    [InlineData(Accounts + "(dosync (loop [i 0] (when (< i 3) (swap! a inc) (recur (inc i))))) @a", "103")]
    public void DosyncChangesTrefs(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(swap! (tref 1) inc)")]
    [InlineData("(reset! (tref 1) 2)")]
    [InlineData("(dosync (swap! (atom 1) inc))")]
    [InlineData("(dosync (reset! (atom 1) 2))")]
    [InlineData("(dosync (compare-and-set! (atom 1) 1 2))")]
    [InlineData("(dosync)")]
    [InlineData("(dosync (spawn (fn [] 1)))")]
    [InlineData("(def c (chan 1)) (dosync (>!! c 1))")]
    [InlineData("(def c (chan 1)) (dosync (offer! c 1))")]
    [InlineData("(def c (chan 1)) (dosync (chan-put c 1))")]
    [InlineData("(defn-async f [] 1) (dosync (f))")]
    [InlineData("(dosync (await (System.Threading.Tasks.Task:FromResult 1)))")]
    [InlineData("(loop [i 0] (dosync (recur (inc i))))")]
    [InlineData("(tref (mutable-dict))")]
    [InlineData("(def r (tref 1)) (dosync (reset! r (mutable-set 1)))")]
    [InlineData("(after-commit (println 1))")]
    [InlineData("(dosync (group-join :workers))")]
    [InlineData("(def c (chan)) (dosync (from-reader (->reader c)))")]
    [InlineData("(def a (tref 1 :validator (fn [n] true))) (def b (tref 1)) (set-validator! a (fn [n] (when (> n 1) (reset! b -1)) true)) (dosync (swap! a inc))")]
    [InlineData("(defn f [] (dosync (after-commit (recur)))) (f)")]
    [InlineData("(def a (agent 1)) (dosync (restart-agent a 2))")]
    public void WhatATransactionCannotDoIsAnError(string source) => Assert.Throws<EvalException>(() => Eval(source));

    [Fact]
    public void AFailedTransactionSendsNothingAndRunsNothingAfterCommit()
    {
        Assert.Equal("(0 0)", Eval(
            """
            (def told (atom 0))
            (def ran (atom 0))
            (def counter (agent 0))
            (try (dosync (send counter inc) (after-commit (swap! ran inc)) (throw (new System.Exception "no")))
              (catch System.Exception e nil))
            (await counter)
            (list @counter @ran)
            """));
    }

    [Fact]
    public void SendsAndAfterCommitHappenOnceHoweverOftenTheBodyRuns()
    {
        Assert.Equal("(2 1 1)", Eval(
            """
            (def r (tref 0))
            (def attempts (mutable-dict (:n 0)))
            (def ran (atom 0))
            (def counter (agent 0))
            (defn commit-elsewhere []
              (let [other (new System.Threading.Thread (fn [] (dosync (swap! r inc))))]
                (.Start other)
                (.Join other)))
            (dosync
              (put! attempts :n (inc (get attempts :n)))
              (send counter inc)
              (after-commit (swap! ran inc))
              (swap! r inc)
              (when (= (get attempts :n) 1) (commit-elsewhere)))
            (await counter)
            (list (get attempts :n) @counter @ran)
            """));
    }

    [Fact]
    public void AMessageToAGroupIsSentOnCommit()
    {
        Assert.Equal("(:aborted :committed)", Eval(
            """
            (def seen (atom ()))
            (def joined (chan 1))
            (def member (spawn (fn-async []
                                 (group-join :workers)
                                 (>! joined true)
                                 (dotimes [i 2] (receive m (swap! seen (fn [s] (concat s (list m)))))))))
            (<!! joined)
            (try (dosync (group-send :workers :lost) (throw (new System.Exception "no"))) (catch System.Exception e nil))
            (send member :aborted)
            (dosync (group-send :workers :committed))
            (await (wait-exit member))
            @seen
            """));
    }

    [Fact]
    public void ALazySequenceReadInAFailedTransactionIsProducedAgain()
    {
        Assert.Equal("(1 1)", Eval(
            """
            (def a (tref 1))
            (def items (map (fn [x] (+ x @a)) [0]))
            (try (dosync (reset! a 100) (first items) (throw (new System.Exception "no"))) (catch System.Exception e nil))
            (list @a (first items))
            """));
    }

    [Fact]
    public void AWatchThatThrowsDoesNotStopWhatElseTheCommitDoes()
    {
        Assert.Equal("(1 1 true)", Eval(
            """
            (def a (tref 0))
            (def b (tref 0))
            (def told (atom 0))
            (def ran (atom false))
            (add-watch a :bad (fn [key ref old new] (throw (new System.Exception "watch"))))
            (add-watch b :good (fn [key ref old new] (swap! told inc)))
            (def failed (try (dosync (swap! a inc) (swap! b inc) (after-commit (reset! ran true))) (catch System.Exception e e)))
            (list @a @told @ran)
            """));
    }

    // b is read after a, so it can be ahead of a but never behind it, unless half of a commit was seen.
    [Fact]
    public void AReadOutsideATransactionSeesNoHalfOfACommit()
    {
        Assert.Equal("0", Eval(
            """
            (def a (tref 0))
            (def b (tref 0))
            (def writer (new System.Threading.Thread (fn [] (doseq [i (range 3000)] (dosync (swap! a inc) (swap! b inc))))))
            (.Start writer)
            (def torn (atom 0))
            (while (.IsAlive writer)
              (let [first-read @a
                    second-read @b]
                (when (< second-read first-read) (swap! torn inc))))
            @torn
            """));
    }

    [Fact]
    public void ACatchCannotTakeAConflict()
    {
        Assert.Equal("(2 2)", Eval(
            """
            (def r (tref 0))
            (def other-tref (tref 0))
            (def attempts (mutable-dict (:n 0)))
            (defn commit-elsewhere []
              (let [other (new System.Threading.Thread (fn [] (dosync (swap! r inc))))]
                (.Start other)
                (.Join other)))
            (dosync
              (put! attempts :n (inc (get attempts :n)))
              (swap! other-tref identity)
              (when (= (get attempts :n) 1) (commit-elsewhere))
              (try (swap! r inc) (catch System.Exception e :caught)))
            (list @r (get attempts :n))
            """));
    }

    [Fact]
    public void ConcurrentTransfersLoseNothing()
    {
        Assert.Equal("(1000 true)", Eval(
            """
            (def a (tref 500))
            (def b (tref 500))
            (def sums (atom true))
            (defn work [from to]
              (fn []
                (doseq [i (range 500)]
                  (dosync (swap! from dec) (swap! to inc))
                  (unless (= 1000 (dosync (+ @a @b))) (reset! sums false)))))
            (def threads (map (fn [i] (new System.Threading.Thread (if (even? i) (work a b) (work b a)))) (range 4)))
            (def started (vec threads))
            (doseq [t started] (.Start t))
            (doseq [t started] (.Join t))
            (list (+ @a @b) @sums)
            """));
    }

    // Each transaction checks what the other changes, which snapshot isolation would let both do.
    [Fact]
    public void TransactionsDoNotSkewEachOthersWrites()
    {
        Assert.Equal("1", Eval(
            """
            (def alice (tref true))
            (def bob (tref true))
            (def gate (new System.Threading.Barrier 2))
            (defn leave [me]
              (let [first-attempt (mutable-set :yes)]
                (dosync
                  (let [both (and @alice @bob)]
                    (when (has? first-attempt :yes)
                      (.Remove first-attempt :yes)
                      (.SignalAndWait gate))
                    (when both (reset! me false))))))
            (def threads (vec (map (fn [me] (new System.Threading.Thread (fn [] (leave me)))) (list alice bob))))
            (doseq [t threads] (.Start t))
            (doseq [t threads] (.Join t))
            (count (filter identity (list @alice @bob)))
            """));
    }

    [Fact]
    public void AValidatorRefusesTheWholeTransaction()
    {
        Assert.Equal("(10 0)", Eval(
            """
            (def a (tref 10 :validator (fn [n] (>= n 0))))
            (def b (tref 0))
            (try (dosync (swap! b + 20) (swap! a - 20)) (catch System.Exception e nil))
            (list @a @b)
            """));
    }

    [Fact]
    public void WatchesAreToldOfACommitOnce()
    {
        Assert.Equal("((0 2))", Eval(
            """
            (def r (tref 0))
            (def seen (atom ()))
            (add-watch r :log (fn [key ref old new] (swap! seen (fn [s] (cons (list old new) s)))))
            (dosync (swap! r inc) (swap! r inc))
            @seen
            """));
    }

    // Runs the program on a thread of its own, so that a retry that is never woken fails the test and does not hang it.
    private static string EvalInTime(string source)
    {
        var result = "";
        ExceptionDispatchInfo? failed = null;
        var run = new Thread(() =>
        {
            try
            {
                result = Eval(source);
            }
            catch (Exception e)
            {
                failed = ExceptionDispatchInfo.Capture(e);
            }
        }) { IsBackground = true };
        run.Start();
        Assert.True(run.Join(TimeSpan.FromSeconds(30)), "still waiting");
        failed?.Throw();
        return result;
    }

    private const string Withdraw =
        "(defn withdraw [account n] (dosync (when (< @account n) (retry)) (swap! account - n))) ";

    [Fact]
    public void ARetryWaitsForWhatItReadToChange()
    {
        Assert.Equal("10", EvalInTime(Withdraw +
            """
            (def a (tref 0))
            (def payer (new System.Threading.Thread (fn [] (doseq [i (range 6)] (System.Threading.Thread:Sleep 5) (dosync (swap! a + 10))))))
            (.Start payer)
            (withdraw a 50)
            (.Join payer)
            @a
            """));
    }

    [Fact]
    public void ARetryInAProcessIsWokenByAnotherProcess()
    {
        Assert.Equal("0", EvalInTime(Withdraw +
            """
            (def a (tref 0))
            (def takers (vec (map (fn [i] (spawn (fn [] (withdraw a 1)))) (range 20))))
            (def giver (spawn (fn [] (dotimes [i 20] (dosync (swap! a inc))))))
            (doseq [t takers] (await (wait-exit t)))
            @a
            """));
    }

    [Fact]
    public void AnAttemptThatRetriesSendsNothing()
    {
        Assert.Equal("1", EvalInTime(
            """
            (def ready (tref false))
            (def counter (agent 0))
            (def waiter (new System.Threading.Thread (fn [] (dosync (send counter inc) (unless @ready (retry))))))
            (.Start waiter)
            (System.Threading.Thread:Sleep 20)
            (dosync (reset! ready true))
            (.Join waiter)
            (await counter)
            @counter
            """));
    }

    [Fact]
    public void ACatchCannotTakeARetry()
    {
        Assert.Equal(":done", EvalInTime(
            """
            (def ready (tref false))
            (def setter (new System.Threading.Thread (fn [] (System.Threading.Thread:Sleep 20) (dosync (reset! ready true)))))
            (.Start setter)
            (dosync (try (if @ready :done (retry)) (catch System.Exception e :caught)))
            """));
    }

    [Fact]
    public async Task AHostThatNeverWaitsIsToldWhenARetryWould()
    {
        using var evaluator = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(
            () => evaluator.EvalAllAsync("(def ready (tref false))\n(dosync (unless @ready (retry)))"));
        Assert.Equal(
            """
            error: Cannot block here
              ┌─ input:2:1
              │
            2 │ (dosync (unless @ready (retry)))
              │ ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^ this would block until another transaction commits

            dosync: cannot block here, and this retry has to wait for a tref to change

            Use (await (dosync-async ...)), which waits without blocking.
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
    }

    private const string Two = "(def a (tref 0)) (def b (tref 10)) ";
    private const string Take =
        "(defn take-from [account] (dosync (when (= @account 0) (retry)) (swap! account dec) @account)) ";

    [Theory]
    [InlineData(Two + Take + "(dosync (or-else (take-from a) (take-from b)))", "9")]
    [InlineData(Two + Take + "(dosync (or-else (take-from b) (take-from a)))", "9")]
    [InlineData("(dosync (or-else (retry) (retry) :third))", ":third")]
    [InlineData(Two + "(dosync (or-else (do (swap! b inc) (retry)) :second)) @b", "10")]
    [InlineData(Two + "(dosync (swap! b inc) (or-else (do (swap! b inc) (retry)) @b))", "11")]
    [InlineData(Two + "(dosync (or-else (or-else (do (reset! a 1) (retry)) (do (reset! b 1) (retry))) (list @a @b)))", "(0 10)")]
    public void OrElseTakesTheFirstBranchThatDoesNotRetry(string source, string expected) =>
        Assert.Equal(expected, EvalInTime(source));

    [Fact]
    public void WhenEveryBranchRetriesAChangeToWhatAnyReadWakesIt()
    {
        Assert.Equal("(\"a\" \"b\")", EvalInTime(
            """
            (def a (tref nil))
            (def b (tref nil))
            (defn take-one [box] (dosync (let [x @box] (if (nil? x) (retry) (do (reset! box nil) x)))))
            (defn put-later [box x]
              (.Start (new System.Threading.Thread (fn [] (System.Threading.Thread:Sleep 20) (dosync (reset! box x))))))
            (put-later a "a")
            (def first-got (dosync (or-else (take-one a) (take-one b))))
            (put-later b "b")
            (list first-got (dosync (or-else (take-one a) (take-one b))))
            """));
    }

    [Fact]
    public void ABranchThatRetriesSendsNothingAndRunsNothingAfterCommit()
    {
        Assert.Equal("(1 1)", EvalInTime(
            """
            (def told (atom 0))
            (def ran (atom 0))
            (def counter (agent 0))
            (dosync
              (or-else
                (do (send counter + 100) (after-commit (swap! ran + 100)) (retry))
                (do (send counter inc) (after-commit (swap! ran inc)))))
            (await-for 10000 counter)
            (list @counter @ran)
            """));
    }

    [Fact]
    public void ALazySequenceReadInAnAbandonedBranchIsProducedAgain()
    {
        Assert.Equal("(1)", EvalInTime(
            """
            (def a (tref 1))
            (def items (map (fn [x] (+ x @a)) [0]))
            (dosync (or-else (do (reset! a 100) (first items) (retry)) nil))
            (list (first items))
            """));
    }

    [Theory]
    [InlineData("(def a (tref 1)) (await (dosync-async (swap! a inc)))", "2")]
    [InlineData("(def a (tref 1)) (def x 5) (await (dosync-async (def x @a) (swap! a + x)))", "2")]
    [InlineData("(def a (tref 1)) (await (dosync-async (or-else (retry) @a)))", "1")]
    [InlineData("(def a (tref 1)) (defn-async f [] (await (dosync-async (reset! a 7)))) (await (f))", "7")]
    public void DosyncAsyncGivesATaskForTheTransaction(string source, string expected) =>
        Assert.Equal(expected, EvalInTime(source));

    [Fact]
    public async Task DosyncAsyncWaitsWithoutBlocking()
    {
        using var evaluator = new Evaluator();
        // A host that never waits gets as far as the retry, and is given the task.
        var result = await evaluator.EvalAllAsync(
            """
            (def ready (tref false))
            (def told (atom 0))
            (def waiting (dosync-async (unless @ready (retry)) (after-commit (swap! told inc)) :went))
            (dosync (reset! ready true))
            (list (await waiting) @told)
            """);
        Assert.Equal("(:went 1)", result.ToSyntax());
    }

    [Fact]
    public void ManyProcessesCanWaitOnOneTref()
    {
        Assert.Equal("0", EvalInTime(
            """
            (def a (tref 0))
            (defn-async take-one [] (await (dosync-async (when (= @a 0) (retry)) (swap! a dec))))
            (def takers (vec (map (fn [i] (spawn (fn-async [] (await (take-one))))) (range 200))))
            (dotimes [i 200] (dosync (swap! a inc)))
            (doseq [t takers] (await (wait-exit t)))
            @a
            """));
    }

    [Theory]
    [InlineData("(fn [] (dosync (when (= @box 0) (retry)) (reset! box 0)))")]
    [InlineData("(fn-async [] (await (dosync-async (when (= @box 0) (retry)) (reset! box 0))))")]
    public void AProcessEndedWhileItWaitsTakesNothing(string taker)
    {
        Assert.Equal("1", EvalInTime(
            $"""
            (def box (tref 0))
            (def waiting (spawn {taker}))
            (System.Threading.Thread:Sleep 50)
            (exit waiting :kill)
            (await (wait-exit waiting))
            (dosync (reset! box 1))
            (System.Threading.Thread:Sleep 100)
            @box
            """));
    }

    // Each side waits for the other to move, so one wake that was lost would leave both waiting.
    [Fact]
    public void NoWakeIsLost()
    {
        Assert.Equal("4000", EvalInTime(
            """
            (def turn (tref 0))
            (defn player [mine]
              (fn []
                (dotimes [i 2000]
                  (dosync
                    (unless (= mine (mod @turn 2)) (retry))
                    (swap! turn inc)))))
            (def threads (vec (map (fn [m] (new System.Threading.Thread (player m))) [0 1])))
            (doseq [t threads] (.Start t))
            (doseq [t threads] (.Join t))
            @turn
            """));
    }

    // As a UI thread does, the scheduler runs one thing at a time, so a wait that needs it to carry on never ends.
    [Fact]
    public async Task ARetryIsWokenOnASchedulerThatRunsOneThingAtATime()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(def a (tref 0))");
        var one = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        var waiting = Task.Factory.StartNew(
            () => evaluator.EvalAll("(dosync (when (= @a 0) (retry)) :woken)").ToSyntax(),
            TestContext.Current.CancellationToken, TaskCreationOptions.None, one);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        var setter = new Thread(() => evaluator.EvalAll("(dosync (reset! a 1))"));
        setter.Start();
        setter.Join();
        Assert.Equal(":woken", await waiting.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void EndingAProcessEndsItsDosyncAsync()
    {
        Assert.Equal("true", EvalInTime(
            """
            (def box (tref 0))
            (def cleaned (promise-chan))
            (def waiting (spawn (fn-async []
                                  (try (await (dosync-async (when (= @box 0) (retry))))
                                    (finally (offer! cleaned true))))))
            (System.Threading.Thread:Sleep 50)
            (exit waiting :kill)
            (<!! cleaned)
            """));
    }

    // The other ways these go wrong have cases in ErrorCases.
    [Theory]
    [InlineData("(def a (tref 1)) (dosync (reset! a 2) (retry))")]
    [InlineData("(dosync (or-else (retry) (retry)))")]
    [InlineData("(await (dosync-async (retry)))")]
    [InlineData("(def a (tref 1 :validator (fn [n] (< n 2)))) (await (dosync-async (swap! a inc)))")]
    public void AWaitThatCannotBeIsAnError(string source) => Assert.Throws<EvalException>(() => EvalInTime(source));

    [Theory]
    [InlineData("(def a (tref 1)) (dosync (commute! a + 2 3)) @a", "6")]
    [InlineData("(def a (tref 1)) (dosync (commute! a inc))", "nil")]
    [InlineData("(def a (tref 1)) (list (dosync (commute! a inc) (commute! a * 10) @a) @a)", "(20 20)")]
    [InlineData("(def a (tref 1)) (dosync (swap! a inc) (commute! a * 10)) @a", "20")]
    [InlineData("(def a (tref 1)) (dosync (commute! a inc) (reset! a 7)) @a", "7")]
    [InlineData("(def a (tref 1)) (dosync (commute! a inc) (swap! a * 10)) @a", "20")]
    [InlineData("(def a (tref 0)) (def b (tref 0)) (dosync (or-else (do (commute! a inc) (commute! b inc) (retry)) (commute! b + 5))) (list @a @b)", "(0 5)")]
    [InlineData("(def a (tref 0)) (dosync (commute! a inc) (or-else (do (commute! a inc) @a (retry)) :other)) @a", "1")]
    [InlineData("(def a (tref 0)) (def seen (atom nil)) (add-watch a :w (fn [k r old new] (reset! seen (list old new)))) (dosync (commute! a inc) (commute! a inc)) @seen", "(0 2)")]
    [InlineData("(def a (tref 1 :validator (fn [n] (< n 2)))) (try (dosync (commute! a inc)) (catch System.Exception e nil)) @a", "1")]
    public void CommuteChangesATrefWhenTheTransactionCommits(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    // Another thread commits to the tref while the body runs, which only commute! lets pass.
    [Theory]
    [InlineData("(commute! total inc)", "(2 1)")]
    [InlineData("(commute! total inc) @total", "(2 2)")]
    [InlineData("@total (commute! total inc)", "(2 2)")]
    [InlineData("(swap! total inc)", "(2 2)")]
    public void ACommuteDoesNotRunTheBodyAgainUnlessTheBodyReadTheTref(string body, string expected)
    {
        Assert.Equal(expected, Eval(
            $$"""
            (def total (tref 0))
            (def runs (atom 0))
            (def gate (new System.Threading.Barrier 2))
            (def other (new System.Threading.Thread (fn []
                (.SignalAndWait gate) (dosync (swap! total inc)) (.SignalAndWait gate))))
            (.Start other)
            (def counted (mutable-dict (:n 0)))
            (dosync
              {{body}}
              (put! counted :n (inc (get counted :n)))
              (when (= (get counted :n) 1) (.SignalAndWait gate) (.SignalAndWait gate)))
            (.Join other)
            (list @total (get counted :n))
            """));
    }

    [Fact]
    public void ConcurrentCommutesLoseNothingAndKeepToTheValidator()
    {
        Assert.Equal("(1000 1000)", Eval(
            """
            (def total (tref 0 :validator (fn [n] (<= n 1000))))
            (def refused (atom 0))
            (def threads (vec (map (fn [i] (new System.Threading.Thread (fn []
                (dotimes [j 500]
                  (try (dosync (commute! total inc))
                    (catch System.Exception e (swap! refused inc)))))))
              (range 4))))
            (doseq [t threads] (.Start t))
            (doseq [t threads] (.Join t))
            (list @total @refused)
            """));
    }

    private const string Shelf = "(def a (tref 0)) (def b (tref 0)) (defn take-one [s] (do (when (= @s 0) (retry)) (swap! s dec) :got)) ";

    [Theory]
    [InlineData("(dosync (or-else (take-one a) (after 30 :gave-up)))", ":gave-up")]
    [InlineData("(dosync (or-else (take-one a) (take-one b) (after 0 :gave-up)))", ":gave-up")]
    [InlineData("(await (dosync-async (or-else (take-one a) (after 30 :gave-up))))", ":gave-up")]
    [InlineData("(list (dosync (or-else (do (swap! a inc) (retry)) (after 10 (swap! b inc) :late))) @a @b)", "(:late 0 1)")]
    [InlineData("(dosync (or-else (retry) (after 10 :x)))", ":x")]
    [InlineData("(list (dosync (list (or-else (take-one a) (after 20 :first)) (or-else (take-one b) (after 40 :second)))) 1)", "((:first :second) 1)")]
    [InlineData("(dosync (or-else (or-else (take-one a) (after 10 (retry))) (after 40 :outer)))", ":outer")]
    [InlineData("(def later (dosync-async (or-else (take-one a) (after nil :gave-up)))) (dosync (reset! a 1)) (await later)", ":got")]
    [InlineData("(def later (dosync-async (or-else (take-one a) (after 60000 :gave-up)))) (dosync (reset! a 1)) (list (await later) @a)", "(:got 0)")]
    public void OrElseGivesUpAfterATime(string source, string expected) => Assert.Equal(expected, EvalInTime(Shelf + source));

    [Fact]
    public void ChangesThatDoNotSatisfyARetryDoNotRestartItsTimeLimit()
    {
        Assert.Equal(":gave-up", EvalInTime(
            """
            (def a (tref 0))
            (def done (atom false))
            (def busy (new System.Threading.Thread (fn []
                (while (not @done) (dosync (swap! a dec)) (System.Threading.Thread:Sleep 5)))))
            (.Start busy)
            (def result (dosync (or-else (do (when (< @a 1) (retry)) :got) (after 80 :gave-up))))
            (reset! done true)
            result
            """));
    }

    // The body takes another path when it runs again, and each limit must still be its own. The first limit of
    // quick has to outlast the 5 ms before the rerun, however late a loaded machine wakes.
    [Fact]
    public void ATimeLimitIsNotTakenByAnotherAfterARerun()
    {
        Assert.Equal(":slow-not-yet", EvalInTime(
            """
            (def a (tref 0))
            (def fast (tref true))
            (def later (dosync-async
              (if @fast
                  (or-else (do (when (= @a 0) (retry)) :got) (after 20000 :fast-gave-up))
                  (or-else (do (when (= @a 0) (retry)) :got) (after 60000 :slow-gave-up)))))
            (def quick (dosync-async
              (if @fast
                  (or-else (do (when (= @a 0) (retry)) :got) (after 500 :quick-gave-up))
                  (or-else (do (when (= @a 0) (retry)) :got) (after 60000 :slow-not-yet-up)))))
            (System.Threading.Thread:Sleep 5)
            (dosync (reset! fast false))
            (System.Threading.Thread:Sleep 700)
            (dosync (reset! a 1))
            (if (= (await quick) :got) :slow-not-yet (await quick))
            """));
    }

    [Theory]
    [InlineData("(swap! a inc) (commute! b inc)")]
    [InlineData("(commute! b inc) (swap! a inc)")]
    [InlineData("(commute! a inc) (commute! b inc)")]
    public void AValidatorSeesWhatTheTransactionCommutes(string body)
    {
        Assert.Equal("(4 5)", Eval(
            $$"""
            (def b (tref 5))
            (def a (tref 4 :validator (fn [n] (<= (+ n @b) 10))))
            (try (dosync {{body}}) (catch System.Exception e nil))
            (list @a @b)
            """));
    }

    [Fact]
    public void ACommuteThatThrowsWhenReadIsNotLost()
    {
        Assert.Equal("(\"failed\" 1)", Eval(
            """
            (def a (tref 1))
            (def result
              (try
                (dosync
                  (commute! a + 5)
                  (commute! a (fn [n] (throw (new System.Exception "no"))))
                  (try @a (catch System.Exception e nil)))
                "committed"
                (catch System.Exception e "failed")))
            (list result @a)
            """));
    }

    [Fact]
    public void ACommuteThatIsAlwaysOvertakenGivesUp()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(
            """
            (def a (tref 0))
            (def calls (mutable-dict (:n 0)))
            (def go (new System.Threading.SemaphoreSlim 0))
            (def gone (new System.Threading.SemaphoreSlim 0))
            (def other (new System.Threading.Thread (fn []
              (while true (.Wait go) (dosync (swap! a inc)) (.Release gone)))))
            (set! (.IsBackground other) true)
            (.Start other)
            (defn overtake [] (.Release go) (.Wait gone))
            (dosync (commute! a (fn [n] (put! calls :n (inc (get calls :n))) (overtake) (inc n))))
            """));
        Assert.Contains("gave up", error.Message);
        Assert.Equal("10000", evaluator.EvalAll("(get calls :n)").ToSyntax());
    }

    // Commits to a tref from another thread, the first time that (overtake) is called.
    internal const string Overtaken =
        """
        (def a (tref 0))
        (def b (tref 0))
        (def go (new System.Threading.SemaphoreSlim 0))
        (def gone (new System.Threading.SemaphoreSlim 0))
        (def other (new System.Threading.Thread (fn []
          (.Wait go) (dosync (swap! a inc)) (.Release gone))))
        (set! (.IsBackground other) true)
        (.Start other)
        (def overtaken (mutable-dict))
        (defn overtake []
          (when (not (.ContainsKey overtaken :done))
            (put! overtaken :done true)
            (.Release go)
            (.Wait gone)))

        """;

    [Theory]
    [InlineData("(dosync (swap! b inc))", "(0 0)")]
    [InlineData("(dosync @a (overtake) (swap! b inc))", "(1 0)")]
    [InlineData("(dosync (swap! b inc) (overtake) @a)", "(1 0)")]
    [InlineData("(dosync @a (overtake) (swap! a inc))", "(1 0)")]
    [InlineData("(dosync (reset! a 5) (overtake))", "(1 0)")]
    [InlineData("(dosync (commute! a (fn [n] (overtake) (inc n))))", "(1 0)")]
    public void ConflictsAreCountedAgainstTheTrefThatChanged(string body, string expected) =>
        Assert.Equal(expected, Eval(Overtaken + body + " (list (tref-conflicts a) (tref-conflicts b))"));

    // A thread's transaction is used again by its next one, which must find nothing of the last in it.
    [Theory]
    [InlineData("(dosync (swap! a inc) (send log conj 1) (after-commit (swap! n inc))) (dosync (swap! b inc)) (await log) (list @a @b @log @n)", "(1 1 [1] 1)")]
    [InlineData("(try (dosync (reset! a 9) (send log conj 1) (throw (new System.Exception \"no\"))) (catch System.Exception e nil)) (dosync (swap! b inc)) (await log) (list @a @b @log)", "(0 1 [])")]
    [InlineData("(try (dosync (commute! a inc) (throw (new System.Exception \"no\"))) (catch System.Exception e nil)) (dosync (swap! b inc)) (list @a @b)", "(0 1)")]
    [InlineData("(dosync (swap! a inc) (after-commit (dosync (swap! b inc)) (swap! n inc)) (after-commit (swap! n inc))) (list @a @b @n)", "(1 1 2)")]
    [InlineData("(add-watch a :w (fn [k r old new] (dosync (swap! b inc)))) (dosync (swap! a inc) (after-commit (swap! n inc))) (list @a @b @n)", "(1 1 1)")]
    public void ATransactionStartsWithNothingOfTheLast(string body, string expected) =>
        Assert.Equal(expected, Eval("(def a (tref 0)) (def b (tref 0)) (def n (atom 0)) (def log (agent [])) " + body));

    // (ran) counts the runs of a body, which an atom can't as it can't be changed inside dosync.
    private const string Runs = "(def runs (mutable-dict (:n 0))) (defn ran [] (put! runs :n (inc (get runs :n))) (get runs :n)) ";

    // Each result ends with how many times the body ran.
    [Theory]
    [InlineData("(def r (dosync :isolation :snapshot (ran) (list @b (do (overtake) @a)))) (list r @a (get runs :n))", "((0 0) 1 1)")]
    [InlineData("(def r (dosync (ran) (list @b (do (overtake) @a)))) (list r @a (get runs :n))", "((0 1) 1 2)")]
    [InlineData("(dosync :isolation :snapshot (ran) @a (overtake) (swap! b inc)) (list @a @b (get runs :n))", "(1 1 1)")]
    [InlineData("(dosync :isolation :serializable (ran) @a (overtake) (swap! b inc)) (list @a @b (get runs :n))", "(1 1 2)")]
    [InlineData("(dosync :isolation :snapshot (ran) @a (overtake) (swap! a inc)) (list @a (get runs :n))", "(2 2)")]
    [InlineData("(dosync :isolation :snapshot (ran) (overtake) (reset! a 7)) (list @a (get runs :n))", "(7 2)")]
    [InlineData("(await (dosync-async :isolation :snapshot (ran) @a (overtake) (swap! b inc))) (list @a @b (get runs :n))", "(1 1 1)")]
    [InlineData("(defn bump [] (dosync (swap! b inc))) (dosync :isolation :snapshot (ran) @a (overtake) (bump)) (list @a @b (get runs :n))", "(1 1 1)")]
    [InlineData("(dosync (ran) (dosync :isolation :snapshot @a (overtake) (swap! b inc))) (list @a @b (get runs :n))", "(1 1 2)")]
    public void SnapshotIsolationReadsAsOfItsStartAndChecksOnlyWhatItWrites(string source, string expected) =>
        Assert.Equal(expected, Eval(Overtaken + Runs + source));

    // More commits than a tref keeps the values of.
    [Fact]
    public void ASnapshotThatIsTooFarBehindRunsAgain() =>
        Assert.Equal("(200 2)", Eval(
            """
            (def a (tref 0))
            (def runs (mutable-dict (:n 0)))
            (defn ran [] (put! runs :n (inc (get runs :n))) (get runs :n))
            (def go (new System.Threading.SemaphoreSlim 0))
            (def gone (new System.Threading.SemaphoreSlim 0))
            (def other (new System.Threading.Thread (fn []
              (.Wait go) (dotimes [i 200] (dosync (swap! a inc))) (.Release gone))))
            (set! (.IsBackground other) true)
            (.Start other)
            (def seen (dosync :isolation :snapshot
              (when (= (ran) 1) (.Release go) (.Wait gone))
              @a))
            (list seen (get runs :n))
            """));

    // Writers move money about while snapshots add it up, which must always come to what there is.
    [Fact]
    public void ASnapshotNeverSeesHalfOfACommit() =>
        Assert.Equal("(true 400)", Eval(
            """
            (def accounts (apply list (map (fn [i] (tref 100)) (range 4))))
            (def right (atom true))
            (defn mover [from to]
              (new System.Threading.Thread (fn []
                (dotimes [i 3000] (dosync (swap! from - 1) (swap! to + 1))))))
            (defn total [] (reduce (fn [sum account] (+ sum @account)) 0 accounts))
            (def movers (list (mover (first accounts) (second accounts))
                              (mover (second accounts) (first accounts))
                              (mover (nth accounts 2) (nth accounts 3))))
            (doseq [t movers] (.Start t))
            (dotimes [i 3000]
              (when (not (= (dosync :isolation :snapshot (total)) 400))
                (reset! right false)))
            (doseq [t movers] (.Join t))
            (list @right (dosync (total)))
            """));

    // What else a transaction can do, under snapshot isolation. (overtake) commits an increment of a.
    [Theory]
    // or-else: what a branch read is as of the start, and what it wrote is dropped if it retries.
    [InlineData("(def r (dosync :isolation :snapshot (ran) (or-else (do (swap! b inc) (retry)) (do (overtake) @a)))) (list r @a @b (get runs :n))", "(0 1 0 1)")]
    [InlineData("(dosync :isolation :snapshot (ran) (or-else (do (swap! a inc) (overtake) (retry)) (swap! b inc))) (list @a @b (get runs :n))", "(1 1 1)")]
    [InlineData("(dosync :isolation :snapshot (ran) (or-else (do (overtake) (swap! a inc)) :no)) (list @a (get runs :n))", "(2 2)")]
    // retry: a tref that has already changed wakes it at once, though the snapshot still reads the old value.
    [InlineData("(def r (dosync :isolation :snapshot (ran) (overtake) (when (= @a 0) (retry)) @a)) (list r (get runs :n))", "(1 2)")]
    [InlineData("(def r (await (dosync-async :isolation :snapshot (ran) (overtake) (when (= @a 0) (retry)) @a))) (list r (get runs :n))", "(1 2)")]
    // commute!: it works on the value at the commit, whatever the snapshot reads, unless the tref was read.
    [InlineData("(dosync :isolation :snapshot (ran) (overtake) (commute! a + 10)) (list @a (get runs :n))", "(11 1)")]
    [InlineData("(dosync :isolation :snapshot (ran) @a (overtake) (commute! a + 10)) (list @a (get runs :n))", "(11 2)")]
    [InlineData("(dosync :isolation :snapshot (ran) (commute! a + 10) (overtake) @a) (list @a (get runs :n))", "(11 2)")]
    [InlineData("(def seen (dosync :isolation :snapshot (ran) @b (overtake) (commute! b + 10) @a)) (list seen @a @b (get runs :n))", "(0 1 10 1)")]
    // Validators see what is about to be committed, and otherwise what the snapshot reads.
    [InlineData("(def c (tref 0 :validator (fn [n] (= @a 0)))) (dosync :isolation :snapshot (ran) (overtake) (reset! c 5)) (list @a @c (get runs :n))", "(1 5 1)")]
    [InlineData("(def c (tref 0 :validator (fn [n] (= @a 0)))) (try (dosync (ran) (overtake) (reset! c 5)) (catch System.Exception e nil)) (list @a @c (get runs :n))", "(1 0 2)")]
    [InlineData("(def c (tref 0 :validator (fn [n] (or (= n 0) (= n (+ @b 1)))))) (dosync :isolation :snapshot (ran) (swap! b + 4) (reset! c 5)) (list @b @c (get runs :n))", "(4 5 1)")]
    public void SnapshotIsolationWorksWithTheRestOfATransaction(string source, string expected) =>
        Assert.Equal(expected, Eval(Overtaken + Runs + source));

    // The branch that a snapshot gives up on is still waited on.
    [Fact]
    public void ASnapshotWaitsOnWhatEveryBranchRead() =>
        Assert.Equal(":from-a", Eval(
            """
            (def a (tref 0))
            (def b (tref 0))
            (def got (dosync-async :isolation :snapshot
              (or-else (if (= @a 0) (retry) :from-a)
                       (if (= @b 0) (retry) :from-b))))
            (dosync (swap! a inc))
            (await got)
            """));

    [Theory]
    [InlineData("(dosync :isolation :snapshot :isolation :serializable 1)")]
    [InlineData("(dosync :isolation :snapshot :retries 3 1)")]
    [InlineData("(dosync 1 :isolation :snapshot)")]
    [InlineData("(await (dosync-async 1 :isolation :snapshot))")]
    [InlineData("(dosync :isolation :snapshot (dosync :isolation :serializable 1))")]
    [InlineData("(await (dosync-async :isolation :snapshot (dosync :isolation :serializable 1)))")]
    public void AnIsolationThatWouldBeIgnoredIsAnError(string source) =>
        Assert.Throws<EvalException>(() => Eval(source));

    [Theory]
    [InlineData("(dosync (dosync :isolation :serializable :done))", ":done")]
    [InlineData("(dosync :isolation :snapshot (dosync :isolation :snapshot :done))", ":done")]
    [InlineData("(dosync 1 :done)", ":done")]
    public void AnIsolationThatIsHonouredIsAllowed(string source, string expected) =>
        Assert.Equal(expected, Eval(source));
}
