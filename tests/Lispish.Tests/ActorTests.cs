using System.Collections.Concurrent;
using Lispish;

namespace Lispish.Tests;

/// <summary>What is built on processes: the registry of names, servers that are called, and supervisors.</summary>
public class ActorTests : IDisposable
{
    private readonly Evaluator _evaluator = new();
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
    }

    public void Dispose() => _evaluator.StopProcesses();

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    private string[] Log => [.. _log];

    // ---- registry

    [Fact]
    public async Task ANameFindsTheProcessItWasGiven() =>
        Assert.Equal("true", await Run("""
            (define p (spawn (async-lambda () (receive :never nil))))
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
            (define p (spawn (async-lambda () (receive m (log "got" m)))))
            (register :db p)
            (send :db :hello)
            (await (wait-exit p))
            """);
        Assert.Equal(["got :hello"], Log);
    }

    [Fact]
    public async Task ANameIsFreeAgainWhenItsProcessEnds() =>
        Assert.Equal("nil", await Run("""
            (define p (spawn (async-lambda () nil)))
            (register :db p)
            (await (wait-exit p))
            (whereis :db)
            """));

    [Fact]
    public async Task ANameThatIsTakenCannotBeGivenAgain()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (define a (spawn (async-lambda () (receive :never nil))))
            (define b (spawn (async-lambda () (receive :never nil))))
            (register :db a)
            (register :db b)
            """));
        Assert.Contains("already registered", error.Message);
    }

    [Fact]
    public async Task AProcessThatHasEndedCannotBeGivenAName()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (define p (spawn (async-lambda () nil)))
            (await (wait-exit p))
            (register :db p)
            """));
        Assert.Contains("not alive", error.Message);
    }

    [Fact]
    public async Task AProcessCanBeGivenOnlyOneName()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (define p (spawn (async-lambda () (receive :never nil))))
            (register :one p)
            (register :two p)
            """));
        Assert.Contains("already has a name", error.Message);
    }

    [Fact]
    public async Task UnregisterFreesTheName() =>
        Assert.Equal("nil", await Run("""
            (define p (spawn (async-lambda () (receive :never nil))))
            (register :db p)
            (unregister :db)
            (whereis :db)
            """));

    [Fact]
    public async Task RegisteredListsTheNames() =>
        Assert.Equal("(:a :b)", await Run("""
            (define p (spawn (async-lambda () (receive :never nil))))
            (define q (spawn (async-lambda () (receive :never nil))))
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
          (init (n) n)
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
            (define me (spawn (async-lambda () {{body}})))
            (await (wait-exit me))
            """);
    }

    [Fact]
    public async Task ACallGetsTheReplyAndTheStateIsKept()
    {
        await InProcess("""
            (let (c (spawn counter 5))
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
            (let (c (spawn counter 5))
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
            (let (c (spawn counter 0))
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
            (let (c (spawn counter 1))
              (log (await (call c :later))))
            """);
        Assert.Equal([":done"], Log);
    }

    [Fact]
    public async Task ACallThatIsNotRepliedToTimesOut()
    {
        await InProcess("""
            (let (c (spawn counter 1))
              (log (try (await (call c :slow 30)) (catch System.TimeoutException e "timed out"))))
            """);
        Assert.Equal(["timed out"], Log);
    }

    [Fact]
    public async Task ACallToAServerThatCrashesIsAnErrorForTheCaller()
    {
        await InProcess("""
            (let (c (spawn counter 1))
              (log (try (await (call c :fail)) (catch System.InvalidOperationException e "server ended"))))
            """);
        Assert.Equal(["server ended"], Log);
    }

    [Fact]
    public async Task ACallToAServerThatHasEndedIsAnError()
    {
        await InProcess("""
            (let (c (spawn counter 1))
              (await (wait-exit (spawn (async-lambda () nil))))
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
            (let (c (spawn counter 1))
              (log (await (call c :stop)))
              (log (await (wait-exit c))))
            """);
        Assert.Equal([":bye", ":normal"], Log);
    }

    [Fact]
    public async Task AServerIsCalledByItsName()
    {
        await InProcess("""
            (let (c (spawn counter 7))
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
            (let (c (spawn counter 1))
              (log (try (await (call c :unheard-of)) (catch System.InvalidOperationException e "crashed")))
              (log (process-alive? c)))
            """);
        Assert.Equal(["crashed", "false"], Log);
    }

    [Fact]
    public async Task ManyClientsCallOneServer()
    {
        await Run(Counter + """
            (define-async (wait-downs n)
              (if (> n 0)
                  (do (receive (list :down a b c) nil)
                      (await (wait-downs (- n 1))))))
            (define me (spawn (async-lambda ()
                                (let (c (spawn counter 0))
                                  (doseq (i (range 0 100))
                                    (spawn-monitor (async-lambda () (await (call c (list :add 1))))))
                                  (await (wait-downs 100))
                                  (log (await (call c :get))))))) 
            (await (wait-exit me))
            """);
        Assert.Equal(["100"], Log);
    }
}
