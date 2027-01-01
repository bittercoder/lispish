using Lispish;

namespace Lispish.Tests;

/// <summary>An error in code a macro made points at the call of the macro, and says which macro it was.</summary>
public class MacroErrorTests
{
    private static EvalException Fail(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() =>
        {
            foreach (var expression in Parser.ParseAll(source)) evaluator.Eval(expression);
        });
    }

    [Fact]
    public void PointsAtTheCall()
    {
        var error = Fail("""
            (defmacro bad [x]
              `(+ ~x "one"))
              (bad 1)
            """);
        Assert.Equal("+: expected a Number, but was given \"one\", a String (in expansion of bad)", error.Detail);
        Assert.Equal((3, 3), (error.Position.Line, error.Position.Column));
    }

    [Fact]
    public void AnUnboundNameInATemplatePointsAtTheCall()
    {
        var error = Fail("(defmacro m [] `nowhere)\n(list (m))");
        Assert.Equal("Unbound symbol: nowhere (in expansion of m)", error.Detail);
        Assert.Equal(2, error.Position.Line);
    }

    [Theory]
    [InlineData("(defn f [x] x) (defmacro m [] `(f)) (m)", "The function f takes 1 argument(s)")]
    [InlineData("(defn f [x] x) (defn g [] (m)) (defmacro m [] `(f 1 2)) (+ 1 (g))", "The function f takes 1 argument(s)")]
    public void ACallThatFailsInAnExpansionSaysSo(string source, string start)
    {
        var detail = Fail(source).Detail;
        Assert.StartsWith(start, detail);
        Assert.EndsWith("(in expansion of m)", detail);
    }

    [Fact]
    public void CodeNestedTooDeeplyIsAnError() => SmallStack.Run(() => Assert.Equal(
        "The code made by the macro m is nested too deeply",
        Fail("""
            (defn nest [n acc] (if (= n 0) acc (nest (- n 1) (list 'list acc))))
            (defmacro m [] (nest 200000 1))
            (m)
            """).Detail));

    [Fact]
    public void AnErrorInAnArgumentKeepsItsOwnPlace()
    {
        var error = Fail("(defmacro m [x] `(list ~x))\n(m\n  (nowhere))");
        Assert.Equal("Unbound symbol: nowhere", error.Detail);
        Assert.Equal(3, error.Position.Line);
    }

    [Fact]
    public void AnErrorWhileExpandingKeepsItsPlaceInTheMacro()
    {
        var error = Fail("(defmacro m []\n  (nowhere))\n(m)");
        Assert.Equal("Unbound symbol: nowhere", error.Detail);
        Assert.Equal(2, error.Position.Line);
    }
}
