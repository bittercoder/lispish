namespace Lispish.Playground.Tests;

// An error that can be put right says how, as the whole of what was run with the change made.
public class FixTests
{
    private static async Task<PlaygroundOutput> Fails(string source)
    {
        var output = new List<PlaygroundOutput>();
        await PlaygroundSession.RunOnceAsync(source, output.Add);
        return Assert.Single(output, o => o.Kind == OutputKind.Error);
    }

    [Fact]
    public async Task AFixGivesTheWholeSourceWithTheChangeMade()
    {
        var error = await Fails("; adds\n(define total 1)\n(+ totl 1)");
        var fix = Assert.Single(error.Fixes);
        Assert.Equal(new PlaygroundFix("Did you mean total?", "; adds\n(define total 1)\n(+ total 1)"), fix);
    }

    [Fact]
    public async Task AParseErrorHasItsFixToo() =>
        Assert.Equal("(+ 1 2)", Assert.Single((await Fails("(+ 1 2))")).Fixes).Source);

    [Fact]
    public async Task AFixWithAPartToFillInIsNotOffered() => Assert.Empty((await Fails("(define (f n) (check-arg n false \"a name\" :fix \"<name>\")) (f 1)")).Fixes);

    [Fact]
    public async Task AnErrorWithoutAFixHasNone() => Assert.Empty((await Fails("(/ 1 0)")).Fixes);

    // A session keeps what has run, so the fix it offers leaves out what would be done twice.
    [Fact]
    public async Task AFixInASessionBeginsAtTheFormThatFailed()
    {
        var output = new List<PlaygroundOutput>();
        var session = new PlaygroundSession(output.Add);
        await session.RunAsync("(define n (atom 0))");
        await session.RunAsync("(swap! n inc) (prinln \"hi\")");
        var fix = Assert.Single(Assert.Single(output, o => o.Kind == OutputKind.Error).Fixes);
        Assert.Equal("(println \"hi\")", fix.Source);
    }
}
