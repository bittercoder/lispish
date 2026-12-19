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
}
