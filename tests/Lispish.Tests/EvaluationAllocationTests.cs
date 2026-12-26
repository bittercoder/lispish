namespace Lispish.Tests;

/// <summary>
/// Evaluation allocates nothing it doesn't need. A lambda that captures a local of a method run at every step is easy
/// to write and hard to see, so each place that had one has a bound here. A bound is a little over what is allocated
/// now: raise it only for something that evaluation needs.
/// </summary>
public class EvaluationAllocationTests
{
    [Fact]
    public async Task ExpandingAMacroInAsyncCode()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defmacro one () 1)");
        var call = Parser.ParseAll("(one)")[0];
        await evaluator.EvalAsync(call);

        // The call finishes without waiting, so all of it runs on this thread.
        Assert.InRange(Allocations.Of(() => evaluator.EvalAsync(call).GetAwaiter().GetResult()), 0, 1240);
    }

    [Fact]
    public void EachNameThatLetBinds()
    {
        using var evaluator = new Evaluator();

        var one = Allocated(evaluator, "(let (a 1) a)");
        var five = Allocated(evaluator, "(let (a 1 b 1 c 1 d 1 e 1) a)");

        Assert.InRange((five - one) / 4, 0, 184);
    }

    [Fact]
    public void CallingAFunction()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define (f a b c) a)");

        Assert.InRange(Allocated(evaluator, "(f 1 2 3)"), 0, 456);
    }

    [Theory]
    [InlineData("(.Length a)", 344)]
    [InlineData("(.Item a 0)", 536)]
    public void UsingAMemberOfAnArray(string code, int most)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define a (.ToArray (list 1 2)))");

        Assert.InRange(Allocated(evaluator, code), 0, most);
    }

    [Fact]
    public void ExpandingAliasesWhereThereAreNone()
    {
        var scope = new Environment();

        Assert.Equal(0, Allocations.Of(() => Evaluator.ExpandAliases("System.Math", scope)));
    }

    private static long Allocated(Evaluator evaluator, string code)
    {
        var expression = Parser.ParseAll(code)[0];
        return Allocations.Of(() => evaluator.Eval(expression));
    }
}
