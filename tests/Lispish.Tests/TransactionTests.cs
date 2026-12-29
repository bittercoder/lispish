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
            (await-for 1000 counter)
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
            (await-for 1000 counter)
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
            (await-for 1000 counter)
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

    [Theory]
    [InlineData("(retry)")]
    [InlineData("(dosync (retry))")]
    [InlineData("(def a (tref 1)) (dosync (reset! a 2) (retry))")]
    [InlineData("(def a (tref 1)) (dosync @a (retry 5))")]
    [InlineData("(def a (tref 1 :validator (fn [n] (if (> n 1) (retry) true)))) (dosync (swap! a inc))")]
    public void ARetryThatCannotBeIsAnError(string source) => Assert.Throws<EvalException>(() => EvalInTime(source));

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
}
