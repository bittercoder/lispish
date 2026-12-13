namespace Lispish.Tests;

public partial class AsyncTests
{
    // "log" records what happens, in order, and is what most of these give.
    private const string Logging = """
        (define log (new System.Collections.Generic.List<System.String>))
        (define (note x) (.Add log x) x)
        (define-async (later x) (await (A:Nothing)) x)

        """;

    private const string Logged = "(map (lambda (x) x) log)";

    private static Task<string> Ran(string body) =>
        Eval($"{Logging}(define-async (f) {body} {Logged}) (f)");

    [Theory]
    [InlineData("(try (note (await (later \"a\"))) (finally (note \"f\")))", "(\"a\" \"f\")")]
    [InlineData("(try (await (A:Fails)) (catch System.InvalidOperationException e (note (.Message e))))",
        "(\"broken\")")]
    [InlineData("(try (await (A:Nothing)) (/ 1 0) (catch System.DivideByZeroException e (note \"zero\")))",
        "(\"zero\")")]
    [InlineData("(try (await (A:Cancelled)) (catch System.OperationCanceledException e (note \"cancelled\")))",
        "(\"cancelled\")")]
    [InlineData("(try (throw (new System.Exception \"x\")) (catch System.Exception e (note (await (later \"c\")))) "
        + "(finally (note (await (later \"f\")))))", "(\"c\" \"f\")")]
    [InlineData("(try (note \"b\") (finally (await (A:Nothing)) (note \"f\")))", "(\"b\" \"f\")")]
    [InlineData("(try (await (A:Fails)) (catch System.Exception e :when (await (later false)) (note \"no\")) "
        + "(catch System.Exception e :when (await (later true)) (note \"yes\")))", "(\"yes\")")]
    [InlineData("(try (try (await (A:Fails)) (finally (note (await (later \"inner\"))))) "
        + "(catch System.InvalidOperationException e (note \"outer\")) (finally (note \"last\")))",
        "(\"inner\" \"outer\" \"last\")")]
    [InlineData("(try (try (await (A:Fails)) (catch System.Exception e (await (A:Nothing)) (throw e))) "
        + "(catch System.InvalidOperationException e (note (.Message e))))", "(\"broken\")")]
    [InlineData("(try (try (await (A:Fails)) (finally (throw (new System.TimeoutException \"slow\")))) "
        + "(catch System.TimeoutException e (note (.Message e))))", "(\"slow\")")]
    [InlineData("(note (try (await (later \"value\")) (finally (note \"f\"))))", "(\"f\" \"value\")")]
    public async Task Try_WorksAcrossAnAwait(string body, string expected) =>
        Assert.Equal(expected, await Ran(body));

    [Fact]
    public async Task AnErrorThatIsNotCaught_IsAsItWas()
    {
        var error = await Fails("(define-async (f)\n  (try (await (A:Fails))\n    (catch System.FormatException e 1)\n"
            + "    (finally (await (A:Nothing)))))\n(f)");
        Assert.Equal("await: broken", error.Detail);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Equal(new SourcePosition(3, 8), error.Position);
    }

    [Fact]
    public async Task AwaitInACatchPattern_IsAnError()
    {
        var error = await Fails(
            "(define-async (f) (try 1 (catch (System.Exception :Message (await (A:Later 1))) e 1))) (f)");
        Assert.Equal("await cannot be used in a catch pattern", error.Detail);
    }
}
