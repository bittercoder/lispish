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
            (define parent (spawn (async-lambda ()
                                    (spawn-link (async-lambda () {{Boom}}))
                                    (receive :never nil))))
            (await (wait-exit parent))
            """);
        AssertBoom(reason);
    }

    [Fact]
    public async Task OnlyTheCrashIsReportedAndNotTheEndOfTheOneLinkedToIt()
    {
        await Run($$"""
            (define parent (spawn (async-lambda ()
                                    (spawn-link (async-lambda () {{Boom}}))
                                    (receive :never nil))))
            (await (wait-exit parent))
            """);
        Assert.Single(_crashes);
    }

    [Fact]
    public async Task AProcessThatEndsNormallyDoesNotEndTheOneLinkedToIt()
    {
        await Run("""
            (define parent (spawn (async-lambda ()
                                    (spawn-link (async-lambda () nil))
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
            (define child (spawn (async-lambda () (receive :never nil))))
            (define parent (spawn (async-lambda ()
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
            (define c (spawn (async-lambda () (receive :never nil))))
            (define b (spawn (async-lambda () (link c) (receive :never nil))))
            (define a (spawn (async-lambda () (link b) {{Boom}})))
            (await (wait-exit c))
            """);
        AssertBoom(reason);
    }

    [Fact]
    public async Task AProcessThatIsUnlinkedIsNotEnded()
    {
        await Run($$"""
            (define parent (spawn (async-lambda ()
                                    (let (child (spawn-link (async-lambda () (receive :go {{Boom}}))))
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
            (define gone (spawn (async-lambda () nil)))
            (await (wait-exit gone))
            (define p (spawn (async-lambda () (link gone) (receive :never nil))))
            (await (wait-exit p))
            """);
        Assert.Equal(":noproc", reason);
    }

    // ---- trapping exits

    [Fact]
    public async Task AProcessThatTrapsExitsIsToldWhyALinkedOneEnded()
    {
        await Run($$"""
            (define parent (spawn (async-lambda ()
                                    (trap-exit true)
                                    (let (child (spawn-link (async-lambda () {{Boom}})))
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
            (define parent (spawn (async-lambda ()
                                    (trap-exit true)
                                    (spawn-link (async-lambda () nil))
                                    (receive (list :exit from reason) (log "reason" reason)))))
            (await (wait-exit parent))
            """);
        Assert.Equal(["reason :normal"], Log);
    }

    [Fact]
    public async Task TrapExitGivesWhatItWasBefore()
    {
        var result = await Run("""
            (define p (spawn (async-lambda ()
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
            (define parent (spawn (async-lambda ()
                                    (trap-exit true)
                                    (spawn-link (async-lambda () {{Boom}}))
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
            (define p (spawn (async-lambda () (exit :done) (log "not reached"))))
            (await (wait-exit p))
            """);
        Assert.Equal(":done", reason);
        Assert.Empty(Log);
        Assert.Empty(_crashes);
    }

    [Fact]
    public async Task ExitNormalEndsTheProcessNormally() =>
        Assert.Equal(":normal", await Run("""
            (define p (spawn (async-lambda () (exit :normal) (log "not reached"))))
            (await (wait-exit p))
            """));

    [Fact]
    public async Task ExitingAProcessEndsItWhereItWaits()
    {
        var reason = await Run("""
            (define p (spawn (async-lambda () (receive :never nil))))
            (define killer (spawn (async-lambda () (exit p :shutdown))))
            (await (wait-exit p))
            """);
        Assert.Equal(":shutdown", reason);
        Assert.Empty(_crashes);
    }

    [Fact]
    public async Task ExitingAProcessWithNormalDoesNothingToIt()
    {
        await Run("""
            (define p (spawn (async-lambda () (receive :go (log "alive")))))
            (define killer (spawn (async-lambda () (exit p :normal))))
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
            (define p (spawn (async-lambda ()
                               (trap-exit true)
                               (receive (list :exit from reason) (log "told" reason)))))
            (define killer (spawn (async-lambda () (exit p :please))))
            (await (wait-exit p))
            """);
        Assert.Equal(["told :please"], Log);
    }

    [Fact]
    public async Task KillEndsAProcessThatTrapsExitsAndItsReasonIsKilled()
    {
        var reason = await Run("""
            (define p (spawn (async-lambda ()
                               (trap-exit true)
                               (receive :never nil))))
            (define killer (spawn (async-lambda () (exit p :kill))))
            (await (wait-exit p))
            """);
        Assert.Equal(":killed", reason);
    }

    [Fact]
    public async Task AProcessThatLoopsWithoutWaitingCanBeEnded()
    {
        var reason = await Run("""
            (define-async (spin) (await (spin)))
            (define p (spawn spin))
            (define killer (spawn (async-lambda () (exit p :stop))))
            (await (wait-exit p))
            """);
        Assert.Equal(":stop", reason);
    }

    [Fact]
    public async Task ThoseLinkedToAProcessThatWasExitedAreEndedWithItsReason()
    {
        var reason = await Run("""
            (define b (spawn (async-lambda () (receive :never nil))))
            (define a (spawn (async-lambda () (link b) (receive :never nil))))
            (define killer (spawn (async-lambda () (exit a :shutdown))))
            (await (wait-exit b))
            """);
        Assert.Equal(":shutdown", reason);
    }

    [Fact]
    public async Task ATryDoesNotCatchTheEndOfItsProcess()
    {
        var reason = await Run("""
            (define p (spawn (async-lambda ()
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
            (define p (spawn (async-lambda ()
                               (try (exit :x) (finally (log "cleaned up"))))))
            (await (wait-exit p))
            """);
        Assert.Equal(["cleaned up"], Log);
    }

    [Fact]
    public async Task ATryDoesNotCatchASignalThatEndsTheProcessWhereItWaits()
    {
        var reason = await Run("""
            (define p (spawn (async-lambda ()
                               (try (receive :never nil) (catch System.Exception e (log "caught")))
                               (log "after"))))
            (define killer (spawn (async-lambda () (exit p :stop))))
            (await (wait-exit p))
            """);
        Assert.Equal(":stop", reason);
        Assert.Empty(Log);
    }

    [Fact]
    public async Task KillEndsAProcessThatWaitsForATaskAtOnce()
    {
        var reason = await Run("""
            (define p (spawn (async-lambda () (await (System.Threading.Tasks.Task:Delay 60000)))))
            (define killer (spawn (async-lambda () (exit p :kill))))
            (await (wait-exit p))
            """);
        Assert.Equal(":killed", reason);
    }

    [Fact]
    public async Task ASignalEndsAProcessThatWaitsForATaskAtOnce()
    {
        var reason = await Run("""
            (define p (spawn (async-lambda () (await (System.Threading.Tasks.Task:Delay 60000)))))
            (define killer (spawn (async-lambda () (exit p :stop))))
            (await (wait-exit p))
            """);
        Assert.Equal(":stop", reason);
    }

    [Fact]
    public async Task ThoseLinkedToAProcessThatWaitsForATaskAreEndedAtOnce()
    {
        var reason = await Run("""
            (define a (spawn (async-lambda () (await (System.Threading.Tasks.Task:Delay 60000)))))
            (define b (spawn (async-lambda () (link a) (receive :never nil))))
            (define killer (spawn (async-lambda () (exit a :stop))))
            (await (wait-exit b))
            """);
        Assert.Equal(":stop", reason);
    }

    [Fact]
    public async Task APidSentByTheHostIsNotAProcessToLinkOrMonitorTo()
    {
        await Run("""
            (define p (spawn (async-lambda ()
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
            (define child (spawn (async-lambda () (receive :go nil))))
            (define watcher (spawn (async-lambda ()
                                     (let (ref (monitor child))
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
            (define watcher (spawn (async-lambda ()
                                     (let (child (spawn (async-lambda () {{Boom}})))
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
            (define gone (spawn (async-lambda () nil)))
            (await (wait-exit gone))
            (define watcher (spawn (async-lambda ()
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
            (define child (spawn (async-lambda () (receive :go nil))))
            (define watcher (spawn (async-lambda ()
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
            (define watcher (spawn (async-lambda ()
                                     (let (started (spawn-monitor (async-lambda () nil))
                                           pid (first started)
                                           ref (second started))
                                       (receive (list :down r p reason)
                                                (log (equals r ref) (equals p pid) reason))))))
            (await (wait-exit watcher))
            """);
        Assert.Equal(["true true :normal"], Log);
    }

    [Fact]
    public async Task ARefIsNotAPid() =>
        Assert.Equal("(false true)", await Run("""
            (define p (spawn (async-lambda () (receive :never nil))))
            (define r (spawn (async-lambda () (receive :never nil))))
            (define result nil)
            (define w (spawn (async-lambda ()
                               (let (ref (monitor p))
                                 (set! result (list (pid? ref) (ref? ref)))))))
            (await (wait-exit w))
            result
            """));

    [Fact]
    public async Task TwoMonitorsOfOneProcessEachGetAMessage()
    {
        await Run("""
            (define child (spawn (async-lambda () (receive :go nil))))
            (define watcher (spawn (async-lambda ()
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
    [InlineData("(link (spawn (async-lambda () nil)))", "link: not in a process")]
    [InlineData("(monitor (spawn (async-lambda () nil)))", "monitor: not in a process")]
    [InlineData("(trap-exit true)", "trap-exit: not in a process")]
    [InlineData("(exit :done)", "exit: not in a process")]
    [InlineData("(link 5)", "link: expected a pid, got 5")]
    public async Task TheseNeedAProcess(string source, string message)
    {
        var error = await Assert.ThrowsAsync<EvalException>(() => Run(source));
        Assert.Contains(message, error.Message);
    }
}
