using Lispish;

namespace Lispish.Tests;

/// <summary>A summary in f/with, f/where or f/sort-by, which is the same in every row.</summary>
public class FrameBroadcastTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private const string Sales = """
        (define sales (f/columns :fruit #("apple" "pear" "fig" "plum") :units #(6 3 nil 1)
                                 :tags (list #(1 2) #() #(3) nil)))

        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + Sales + source).ToSyntax();
    }

    [Theory]
    [InlineData("(/ :units (sum :units))", "#(0.6 0.3 nil 0.1)")]
    [InlineData("(- :units (min :units))", "#(5 2 nil 0)")]
    [InlineData("(max :units)", "#(6 6 6 6)")]
    [InlineData("(count)", "#(4 4 4 4)")]
    [InlineData("(mean (* :units 2))", "#(6.666666666666667 6.666666666666667 6.666666666666667 6.666666666666667)")]
    [InlineData("(n-distinct :fruit)", "#(4 4 4 4)")]
    [InlineData("(if (> :units 2) (sum :units) 0)", "#(10 10 0 0)")]
    [InlineData("(let (u (or :units 0)) (/ u (sum u)))", "#(0.6 0.3 0.0 0.1)")]
    [InlineData("(let (u :units) (if (> u 2) (sum u) 0))", "#(10 10 0 0)")]
    [InlineData("(min :units 2)", "#(2 2 nil 1)")]
    // Each of these is of what a row holds, not of the column.
    [InlineData("(count :tags)", "#(2 0 1 0)")]
    [InlineData("(first :tags)", "#(1 nil 3 nil)")]
    public void InWith(string expression, string values) =>
        Assert.Equal(values, Eval($"(f/column (f/with sales :x {expression}) :x)"));

    [Fact]
    public void InWhere() => Assert.Equal("#(\"apple\")",
        Eval("(f/column (f/where sales (> :units (mean :units))) :fruit)"));

    [Fact]
    public void AProgramsOwnSumIsCalledForEachRow() => Assert.Equal("#(7 4 nil 2)",
        Eval("(define (sum x) (if x (+ x 1)))\n(f/column (f/with sales :x (sum :units)) :x)"));

    [Fact]
    public void MaxOfAVariableIsNoSummaryOfTheFrame() => Assert.Equal("#(5 5 5 5)",
        Eval("(define top 5)\n(f/column (f/with sales :x (max top)) :x)"));

    [Fact]
    public void ASummaryOfAnEmptyFrameGivesNoRows() =>
        Assert.Equal("#()", Eval("(f/column (f/with (f/where sales false) :x (sum :units)) :x)"));
}
