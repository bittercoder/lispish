using Lispish;

namespace Lispish.Tests;

/// <summary>An error in code a macro made points at the call of the macro, and says which macro it was.</summary>
public class MacroErrorTests
{
    private static EvalException Fail(string source)
    {
        var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() =>
        {
            foreach (var expression in Parser.ParseAll(source)) evaluator.Eval(expression);
        });
    }

    [Fact]
    public void PointsAtTheCall()
    {
        var error = Fail("""
            (defmacro bad (x)
              `(+ ,x "one"))
              (bad 1)
            """);
        Assert.Equal("+: not a number: \"one\" (in expansion of bad)", error.Detail);
        Assert.Equal((3, 3), (error.Position.Line, error.Position.Column));
    }

    [Fact]
    public void AnUnboundNameInATemplatePointsAtTheCall()
    {
        var error = Fail("(defmacro m () `nowhere)\n(list (m))");
        Assert.Equal("Unbound symbol: nowhere (in expansion of m)", error.Detail);
        Assert.Equal(2, error.Position.Line);
    }

    [Fact]
    public void AnErrorInAnArgumentKeepsItsOwnPlace()
    {
        var error = Fail("(defmacro m (x) `(list ,x))\n(m\n  (nowhere))");
        Assert.Equal("Unbound symbol: nowhere", error.Detail);
        Assert.Equal(3, error.Position.Line);
    }

    [Fact]
    public void AnErrorWhileExpandingKeepsItsPlaceInTheMacro()
    {
        var error = Fail("(defmacro m ()\n  (nowhere))\n(m)");
        Assert.Equal("Unbound symbol: nowhere", error.Detail);
        Assert.Equal(2, error.Position.Line);
    }
}
