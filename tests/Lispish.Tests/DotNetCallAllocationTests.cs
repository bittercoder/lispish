namespace Lispish.Tests;

/// <summary>
/// What calling a .NET member again allocates, measured over a call with a variable as each argument, so that reading
/// the arguments and boxing what comes back are all that evaluation adds. A bound is a little over what is allocated
/// now.
/// </summary>
public class DotNetCallAllocationTests
{
    [Theory]
    // The only method of its name.
    [InlineData("(.Contains set n)", 1400)]
    [InlineData("(System.Numerics.BigInteger:Divide n n)", 1456)]
    // Chosen among several.
    [InlineData("(System.Math:Max n n)", 928)]
    [InlineData("(.Append text s)", 752)]
    [InlineData("(.ToString n)", 688)]
    // A property.
    [InlineData("(.Length s)", 328)]
    public void CallingAMemberAgain(string code, int most)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("""
            (define set (new System.Collections.Generic.HashSet<long>))
            (define text (new System.Text.StringBuilder 100000000))
            (define n 3000)
            (define s "")
            """);
        var call = Parser.ParseAll(code)[0];

        Assert.InRange(Allocations.Of(() => evaluator.Eval(call)), 0, most);
    }
}
