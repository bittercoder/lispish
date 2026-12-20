using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class CalledFromTests
{
    private static EvalException Fails(string source, Evaluator? evaluator = null)
    {
        using var own = new Evaluator();
        return Assert.Throws<EvalException>(() => (evaluator ?? own).EvalAll(source));
    }

    private static string[] Trace(EvalException error) =>
    [
        ..error.Diagnostic.Calls.Select(c => c.Function is null
            ? $"{c.Times} more"
            : $"{c.Function} {c.At.Line}:{c.At.Column}{(c.Times > 1 ? $" x{c.Times}" : "")}")
    ];

    [Fact]
    public void Calls_that_were_waiting_are_listed_innermost_first()
    {
        var error = Fails("(define (f x) (+ x 1))\n(define (g x) (list (f x)))\n(list (g \"a\"))");
        Assert.Equal(["f 2:21", "g 3:7"], Trace(error));
        Assert.EndsWith(
            """
            Called from:

                input:2:21, calling f
                input:3:7, calling g
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void A_tail_call_leaves_no_entry() =>
        Assert.Equal(["g 3:7"], Trace(Fails("(define (f) nope)\n(define (g) (f))\n(list (g))")));

    [Fact]
    public void An_error_outside_any_function_has_no_trace()
    {
        var error = Fails("(+ 1 nope)");
        Assert.Empty(error.Diagnostic.Calls);
        Assert.DoesNotContain("Called from", DiagnosticRenderer.Render(error), StringComparison.Ordinal);
    }

    [Fact]
    public void A_call_the_error_is_already_shown_at_is_not_listed_again() =>
        Assert.Empty(Trace(Fails("(second 5)")));

    [Fact]
    public void Recursion_is_listed_once_with_how_often()
    {
        var error = Fails("(define (deep n) (if (= n 0) nope (+ 1 (deep (- n 1)))))\n(list (deep 100))");
        Assert.Equal(["deep 1:40 x100", "deep 2:7"], Trace(error));
        Assert.Contains("input:1:40, calling deep (100 times)", DiagnosticRenderer.Render(error), StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_trace_keeps_both_ends()
    {
        var source = "(define (f0) nope)\n" + string.Concat(
            Enumerable.Range(1, 30).Select(i => $"(define (f{i}) (list (f{i - 1})))\n")) + "(list (f30))";
        var trace = Trace(Fails(source));
        Assert.Equal(11, trace.Length);
        Assert.StartsWith("f0 ", trace[0], StringComparison.Ordinal);
        Assert.Equal("21 more", trace[8]);
        Assert.Equal("f30 32:7", trace[^1]);
        Assert.Contains("... 21 more calls", DiagnosticRenderer.Render(Fails(source)), StringComparison.Ordinal);
    }

    [Fact]
    public void Recursion_without_end_has_a_short_trace()
    {
        using var own = new Evaluator { MaxCallDepth = 200 };
        var error = Fails("(define (deep n) (+ 1 (deep n)))\n(deep 1)", own);
        Assert.Equal(["deep 1:23 x199", "deep 2:1"], Trace(error));
    }

    [Fact]
    public void The_trace_survives_the_error_being_thrown_again() =>
        Assert.Equal(["f 2:38", "g 3:7"], Trace(Fails(
            "(define (f) nope)\n(define (g) (try (list 0) (list (try (f) (catch System.Exception e (throw e))))))\n(list (g))")));

    [Fact]
    public void The_message_is_as_it_was() =>
        Assert.Equal("Unbound symbol: nope (line 1, column 13)", Fails("(define (f) nope)\n(list (f))").Message);

    [Fact]
    public async Task A_call_from_an_async_function_is_listed()
    {
        using var own = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(() => own.EvalAllAsync(
            "(define (f) nope)\n(define-async (g) (await (System.Threading.Tasks.Task:Delay 1)) (list (f)))\n(await (g))"));
        Assert.Contains("f 2:71", Trace(error));
    }
}
