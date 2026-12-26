using System.Collections.Concurrent;
using Lispish;

namespace Lispish.Tests;

/// <summary>
/// Links, monitors and exit signals: how a process is told that another has ended, and how one ends another, as in
/// Erlang. Everything runs on the processes' one thread, so what happens in what order is the same each time.
/// </summary>
public class LinkTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 1 };
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentQueue<Exception> _crashes = new();

    public LinkTests()
    {
        _evaluator.Define("log", args =>
        {
            _log.Enqueue(string.Join(" ", args.Select(a => a is StringValue s ? s.Value : a.ToSyntax())));
            return NilValue.Instance;
        });
        _evaluator.ProcessCrashed = (_, error) => _crashes.Enqueue(error);
    }

    public void Dispose() => _evaluator.StopProcesses();

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    private string[] Log => [.. _log];

    // A crash's reason is (:error message), and the message says where it was.
    private static void AssertBoom(string reason) =>
        Assert.StartsWith("(:error \"boom", reason);

    private const string Boom = """(throw (new System.InvalidOperationException "boom"))""";

    // ---- links

    [Fact]
    public async Task AProcessThatCrashesEndsTheOneLinkedToItWithTheSameReason()
    {
        var reason = await Run($$"""
            (def parent (spawn (fn-async []
                                 (spawn-link (fn-async [] {{Boom}}))
                                 (receive :never nil))))
            (await (wait-exit parent))
            """);
        AssertBoom(reason);
    }

    [Fact]
    public async Task OnlyTheCrashIsReportedAndNotTheEndOfTheOneLinkedToIt()
    {
        await Run($$"""
            (def parent (spawn (fn-async []
                                 (spawn-link (fn-async [] {{Boom}}))
                                 (receive :never nil))))
            (await (wait-exit parent))
            """);
        Assert.Single(_crashes);
    }

    [Fact]
    public async Task AProcessThatEndsNormallyDoesNotEndTheOneLinkedToIt()
    {
        await Run("""
            (def parent (spawn (fn-async []
                                 (spawn-link (fn-async [] nil))
                                 (receive :go (log "still here")))))
            (send parent :go)
            (await (wait-exit parent))
            """);
        Assert.Equal(["still here"], Log);
    }

    [Fact]
    public async Task ALinkWorksBothWays()
    {
        var reason = await Run($$"""
            (def child (spawn (fn-async [] (receive :never nil))))
            (def parent (spawn (fn-async []
                                 (link child)
                                 {{Boom}})))
            (await (wait-exit parent))
            (await (wait-exit child))
            """);
        AssertBoom(reason);
    }

    [Fact]
    public async Task EndsPassAlongAChainOfLinks()
    {
        var reason = await Run($$"""
            (def c (spawn (fn-async [] (receive :never nil))))
            (def b (spawn (fn-async [] (link c) (receive :never nil))))
            (def a (spawn (fn-async [] (link b) {{Boom}})))
            (await (wait-exit c))
            """);
        AssertBoom(reason);
    }

    [Fact]
    public async Task AProcessThatIsUnlinkedIsNotEnded()
    {
        await Run($$"""
            (def parent (spawn (fn-async []
                                 (let [child (spawn-link (fn-async [] (receive :go {{Boom}})))]
                                   (unlink child)
                                   (send child :go)
                                   (receive :done (log "parent lives"))))))
            (send parent :done)
            (await (wait-exit parent))
            """);
        Assert.Equal(["parent lives"], Log);
    }

    [Fact]
    public async Task LinkingToAProcessThatHasEndedEndsTheLinkerWithNoproc()
    {
        var reason = await Run("""
            (def gone (spawn (fn-async [] nil)))
            (await (wait-exit gone))
            (def p (spawn (fn-async [] (link gone) (receive :never nil))))
            (await (wait-exit p))
            """);
        Assert.Equal(":noproc", reason);
    }

    // ---- trapping exits

    [Fact]
    public async Task AProcessThatTrapsExitsIsToldWhyALinkedOneEnded()
    {
        await Run($$"""
            (def parent (spawn (fn-async []
                                 (trap-exit true)
                                 (let [child (spawn-link (fn-async [] {{Boom}}))]
                                   (receive (list :exit from reason)
                                            (log "exit" (equals from child) reason))))))
            (await (wait-exit parent))
            """);
        var line = Assert.Single(Log);
        AssertBoom(line["exit true ".Length..]);
    }

    [Fact]
    public async Task AProcessThatTrapsExitsIsToldOfANormalEndToo()
    {
        await Run("""
            (def parent (spawn (fn-async []
                                 (trap-exit true)
                                 (spawn-link (fn-async [] nil))
                                 (receive (list :exit from reason) (log "reason" reason)))))
            (await (wait-exit parent))
            """);
        Assert.Equal(["reason :normal"], Log);
    }

    [Fact]
    public async Task TrapExitGivesWhatItWasBefore()
    {
        var result = await Run("""
            (def p (spawn (fn-async []
                            (log (trap-exit true))
                            (log (trap-exit false))
                            (log (trap-exit false)))))
            (await (wait-exit p))
            """);
        Assert.Equal(["false", "true", "false"], Log);
    }

    [Fact]
    public async Task AProcessThatTrapsExitsGoesOnAfterALinkedOneCrashes()
    {
        await Run($$"""
            (def parent (spawn (fn-async []
                                 (trap-exit true)
                                 (spawn-link (fn-async [] {{Boom}}))
                                 (receive (list :exit from reason) nil)
                                 (receive :go (log "went on")))))
            (send parent :go)
            (await (wait-exit parent))
            """);
        Assert.Equal(["went on"], Log);
    }

    // ---- exit

    [Fact]
    public async Task ExitWithAReasonEndsTheProcessWithIt()
    {
        var reason = await Run("""
            (def p (spawn (fn-async [] (exit :done) (log "not reached"))))
            (await (wait-exit p))
            """);
        Assert.Equal(":done", reason);
        Assert.Empty(Log);
        Assert.Empty(_crashes);
    }

    [Fact]
    public async Task ExitNormalEndsTheProcessNormally() =>
        Assert.Equal(":normal", await Run("""
            (def p (spawn (fn-async [] (exit :normal) (log "not reached"))))
            (await (wait-exit p))
            """));

    [Fact]
    public async Task ExitingAProcessEndsItWhereItWaits()
    {
        var reason = await Run("""
            (def p (spawn (fn-async [] (receive :never nil))))
            (def killer (spawn (fn-async [] (exit p :shutdown))))
            (await (wait-exit p))
            """);
        Assert.Equal(":shutdown", reason);
        Assert.Empty(_crashes);
    }

    [Fact]
    public async Task ExitingAProcessWithNormalDoesNothingToIt()
    {
        await Run("""
            (def p (spawn (fn-async [] (receive :go (log "alive")))))
            (def killer (spawn (fn-async [] (exit p :normal))))
            (await (wait-exit killer))
            (send p :go)
            (await (wait-exit p))
            """);
        Assert.Equal(["alive"], Log);
    }

    [Fact]
    public async Task AProcessThatTrapsExitsIsToldOfAnExitSignalAndNotEnded()
    {
        await Run("""
            (def p (spawn (fn-async []
                            (trap-exit true)
                            (receive (list :exit from reason) (log "told" reason)))))
            (def killer (spawn (fn-async [] (exit p :please))))
            (await (wait-exit p))
            """);
        Assert.Equal(["told :please"], Log);
    }

    [Fact]
    public async Task KillEndsAProcessThatTrapsExitsAndItsReasonIsKilled()
    {
        var reason = await Run("""
            (def p (spawn (fn-async []
                            (trap-exit true)
                            (receive :never nil))))
            (def killer (spawn (fn-async [] (exit p :kill))))
            (await (wait-exit p))
            """);
        Assert.Equal(":killed", reason);
    }

    [Fact]
    public async Task AProcessThatLoopsWithoutWaitingCanBeEnded()
    {
        var reason = await Run("""
            (defn-async spin [] (await (spin)))
            (def p (spawn spin))
            (def killer (spawn (fn-async [] (exit p :stop))))
            (await (wait-exit p))
            """);
        Assert.Equal(":stop", reason);
    }

    [Fact]
    public async Task ThoseLinkedToAProcessThatWasExitedAreEndedWithItsReason()
    {
        var reason = await Run("""
            (def b (spawn (fn-async [] (receive :never nil))))
            (def a (spawn (fn-async [] (link b) (receive :never nil))))
            (def killer (spawn (fn-async [] (exit a :shutdown))))
            (await (wait-exit b))
            """);
        Assert.Equal(":shutdown", reason);
    }

    [Fact]
    public async Task ATryDoesNotCatchTheEndOfItsProcess()
    {
        var reason = await Run("""
            (def p (spawn (fn-async []
                            (try (exit :x) (catch System.Exception e (log "caught")))
                            (log "after"))))
            (await (wait-exit p))
            """);
        Assert.Equal(":x", reason);
        Assert.Empty(Log);
    }

    [Fact]
    public async Task AFinallyStillRunsWhenTheProcessEnds()
    {
        await Run("""
            (def p (spawn (fn-async []
                            (try (exit :x) (finally (log "cleaned up"))))))
            (await (wait-exit p))
            """);
        Assert.Equal(["cleaned up"], Log);
    }

    [Fact]
    public async Task ATryDoesNotCatchASignalThatEndsTheProcessWhereItWaits()
    {
        var reason = await Run("""
            (def p (spawn (fn-async []
                            (try (receive :never nil) (catch System.Exception e (log "caught")))
                            (log "after"))))
            (def killer (spawn (fn-async [] (exit p :stop))))
            (await (wait-exit p))
            """);
        Assert.Equal(":stop", reason);
        Assert.Empty(Log);
    }

    [Fact]
    public async Task KillEndsAProcessThatWaitsForATaskAtOnce()
    {
        var reason = await Run("""
            (def p (spawn (fn-async [] (await (System.Threading.Tasks.Task:Delay 60000)))))
            (def killer (spawn (fn-async [] (exit p :kill))))
            (await (wait-exit p))
            """);
        Assert.Equal(":killed", reason);
    }

    [Fact]
    public async Task ASignalEndsAProcessThatWaitsForATaskAtOnce()
    {
        var reason = await Run("""
            (def p (spawn (fn-async [] (await (System.Threading.Tasks.Task:Delay 60000)))))
            (def killer (spawn (fn-async [] (exit p :stop))))
            (await (wait-exit p))
            """);
        Assert.Equal(":stop", reason);
    }

    [Fact]
    public async Task ThoseLinkedToAProcessThatWaitsForATaskAreEndedAtOnce()
    {
        var reason = await Run("""
            (def a (spawn (fn-async [] (await (System.Threading.Tasks.Task:Delay 60000)))))
            (def b (spawn (fn-async [] (link a) (receive :never nil))))
            (def killer (spawn (fn-async [] (exit a :stop))))
            (await (wait-exit b))
            """);
        Assert.Equal(":stop", reason);
    }

    [Fact]
    public async Task APidSentByTheHostIsNotAProcessToLinkOrMonitorTo()
    {
        await Run("""
            (def p (spawn (fn-async []
                            (trap-exit true)
                            (receive (list :exit from reason)
                                     (log (try (monitor from) "no error" (catch System.Exception e "error"))
                                          (try (link from) "no error" (catch System.Exception e "error")))))))
            (exit p :from-outside)
            (await (wait-exit p))
            """);
        Assert.Equal(["error error"], Log);
    }

    // ---- monitors

    [Fact]
    public async Task AMonitorTellsOfAnEndWithTheRefTheProcessAndTheReason()
    {
        await Run("""
            (def child (spawn (fn-async [] (receive :go nil))))
            (def watcher (spawn (fn-async []
                                  (let [ref (monitor child)]
                                    (send child :go)
                                    (receive (list :down r pid reason)
                                             (log "down" (equals r ref) (equals pid child) reason))))))
            (await (wait-exit watcher))
            """);
        Assert.Equal(["down true true :normal"], Log);
    }

    [Fact]
    public async Task AMonitorTellsOfACrashAndDoesNotEndTheWatcher()
    {
        await Run($$"""
            (def watcher (spawn (fn-async []
                                  (let [child (spawn (fn-async [] {{Boom}}))]
                                    (monitor child)
                                    (receive (list :down r pid reason) (log "reason" reason))
                                    (log "still here")))))
            (await (wait-exit watcher))
            """);
        Assert.Equal(2, Log.Length);
        AssertBoom(Log[0]["reason ".Length..]);
        Assert.Equal("still here", Log[1]);
    }

    [Fact]
    public async Task MonitoringAProcessThatHasEndedSaysNoproc()
    {
        await Run("""
            (def gone (spawn (fn-async [] nil)))
            (await (wait-exit gone))
            (def watcher (spawn (fn-async []
                                  (monitor gone)
                                  (receive (list :down r pid reason) (log "reason" reason)))))
            (await (wait-exit watcher))
            """);
        Assert.Equal(["reason :noproc"], Log);
    }

    [Fact]
    public async Task ADemonitoredProcessIsNotTold()
    {
        await Run("""
            (def child (spawn (fn-async [] (receive :go nil))))
            (def watcher (spawn (fn-async []
                                  (demonitor (monitor child))
                                  (send child :go)
                                  (receive (list :down r pid reason) (log "told")
                                           (after 50 (log "not told"))))))
            (await (wait-exit watcher))
            """);
        Assert.Equal(["not told"], Log);
    }

    [Fact]
    public async Task SpawnMonitorGivesThePidAndTheRef()
    {
        await Run("""
            (def watcher (spawn (fn-async []
                                  (let [started (spawn-monitor (fn-async [] nil))
                                        pid (first started)
                                        ref (second started)]
                                    (receive (list :down r p reason)
                                             (log (equals r ref) (equals p pid) reason))))))
            (await (wait-exit watcher))
            """);
        Assert.Equal(["true true :normal"], Log);
    }

    [Fact]
    public async Task ARefIsNotAPid() =>
        Assert.Equal("(false true)", await Run("""
            (def p (spawn (fn-async [] (receive :never nil))))
            (def r (spawn (fn-async [] (receive :never nil))))
            (def result nil)
            (def w (spawn (fn-async []
                            (let [ref (monitor p)]
                              (set! result (list (pid? ref) (ref? ref)))))))
            (await (wait-exit w))
            result
            """));

    [Fact]
    public async Task TwoMonitorsOfOneProcessEachGetAMessage()
    {
        await Run("""
            (def child (spawn (fn-async [] (receive :go nil))))
            (def watcher (spawn (fn-async []
                                  (monitor child)
                                  (monitor child)
                                  (send child :go)
                                  (receive (list :down a b c) (log "one"))
                                  (receive (list :down a b c) (log "two")))))
            (await (wait-exit watcher))
            """);
        Assert.Equal(["one", "two"], Log);
    }

    // ---- outside a process

    [Theory]
    [InlineData("(link (spawn (fn-async [] nil)))", "link: not in a process")]
    [InlineData("(monitor (spawn (fn-async [] nil)))", "monitor: not in a process")]
    [InlineData("(trap-exit true)", "trap-exit: not in a process")]
    [InlineData("(exit :done)", "exit: not in a process")]
    [InlineData("(link 5)", "link: expected a pid, got 5")]
    public async Task TheseNeedAProcess(string source, string message)
    {
        var error = await Assert.ThrowsAsync<EvalException>(() => Run(source));
        Assert.Contains(message, error.Message);
    }
}
