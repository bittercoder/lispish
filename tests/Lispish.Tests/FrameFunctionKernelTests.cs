using Lispish;

namespace Lispish.Tests;

/// <summary>A core function worked out over whole columns gives what calling it a row at a time gives.</summary>
public class FrameFunctionKernelTests
{
    [Theory]
    [InlineData("(set! + -)")]
    [InlineData("(define (+ a b) 42)")]
    public void AnOperatorThatTheProgramChangedIsCalled(string change)
    {
        using var evaluator = new Evaluator();
        var same = evaluator.EvalAll($"""
            (require lispish.frames :as f)
            {change}
            (= (f/column (f/with (f/columns :n #(5 -7)) :x (+ :n 1)) :x) (vector (+ 5 1) (+ -7 1)))
            """);
        Assert.Equal("true", same.ToSyntax());
    }
}
