namespace Lispish.Tests;

// A call that cannot be expanded must be what is reported, not the await around it or beside it.
[TestClass(DisableParallelization = true)]
public class AsyncExpansionErrorTests
{
    [Theory]
    [InlineData("(define-async (f) (match (await (chan-take (to-chan (list 1)))) (:a x) x))")]
    [InlineData("(define-async (f) (let (m (await (chan-take (to-chan (list 1))))) (match m (long a b) a)))")]
    [InlineData("(define-async (f) (await (chan-take (to-chan (list 1)))) (dolist oops (println 1)))")]
    public async Task The_mistake_is_reported_and_not_the_await(string definition)
    {
        using var evaluator = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(() => evaluator.EvalAllAsync(definition + " (await (f))"));
        Assert.DoesNotContain("await can only", error.Message);
    }

    [Fact]
    public void Macroexpand_all_still_reports_a_call_it_cannot_expand()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(macroexpand-all '(match 1 (:a x) x))"));
        Assert.StartsWith("a list is matched with (list :a x)", error.Message);
    }
}
