using Lispish;

namespace Lispish.Tests;

/// <summary>The loops over whole columns give what the core gives a row at a time.</summary>
public class FrameKernelTests
{
    // Longs that a double cannot hold, the ends of the range of each type, and the values that are not numbers.
    private const string Numbers = """
        (require lispish.frames :as f)
        (define longs (list 0 1 -1 9007199254740992 9007199254740993 9223372036854775807 -9223372036854775808))
        (define doubles (list 0.0 -0.0 0.5 -0.5 1.0 9007199254740992.0 9223372036854775807.0 -9223372036854775808.0 1e300
          -1e300 ##NaN ##Inf ##-Inf))
        (define t (f/rows #(:i :d) (apply concat (map (lambda (i) (map (lambda (d) (list i d)) doubles)) longs))))

        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Numbers + source).ToSyntax();
    }

    [Theory]
    [InlineData("=")]
    [InlineData("/=")]
    [InlineData("<")]
    [InlineData(">")]
    [InlineData("<=")]
    [InlineData(">=")]
    public void AnIntAndADoubleCompareAsTheCoreComparesThem(string op)
    {
        foreach (var (left, right) in new[] { (":i", ":d"), (":d", ":i") })
        {
            Assert.Equal("true", Eval($"""
                (= (f/column (f/with t :x ({op} {left} {right})) :x)
                   (f/column (f/with t :x (lambda (row) ({op} (get row {left}) (get row {right})))) :x))
                """));
        }
    }

    [Theory]
    [InlineData("1", ":int")]
    [InlineData("1.5", ":double")]
    [InlineData("##NaN", ":double")]
    [InlineData("1.50M", ":decimal")]
    [InlineData("\"a\"", ":string")]
    [InlineData("true", ":bool")]
    [InlineData("(new System.DateOnly 2026 1 2)", ":date")]
    [InlineData("(new System.DateTime 2026 1 2 3 4 5)", ":date")]
    [InlineData("nil", ":any")]
    [InlineData(":k", ":any")]
    public void ALiteralColumnIsOfTheTypeOfItsValue(string literal, string type)
    {
        var written = literal == ":k" ? "(lit :k)" : literal;
        Assert.Equal("true", Eval($$"""
            (define made (f/with (f/columns :a #(1 2)) :x {{written}}))
            (and (= (f/column made :x) (vector {{literal}} {{literal}}))
                 (= (f/cell (f/schema made) 1 :type) {{type}}))
            """));
    }

    [Theory]
    [InlineData("(f/columns :a #(1 2) :b #(\"x\" nil))", "(f/columns :b #(\"x\" nil) :a #(1 2))", "true")]
    [InlineData("(f/columns :a #(1 2))", "(f/columns :a #(1 3))", "false")]
    [InlineData("(f/columns :a #(1 2))", "(f/columns :a #(1))", "false")]
    [InlineData("(f/columns :a #(1 2))", "(f/columns :b #(1 2))", "false")]
    [InlineData("(f/columns :a #(1 2))", "(f/columns :a #(1 2) :b #(1 2))", "false")]
    [InlineData("(f/columns :a #(1 2))", "(f/columns :a #(1.0 2.0))", "false")]
    [InlineData("(f/columns :a #(1 nil))", "(f/columns :a #(1 0))", "false")]
    [InlineData("(f/columns :a #(##NaN 0.0))", "(f/columns :a #(##NaN -0.0))", "true")]
    [InlineData("(f/columns :a #(1.0M))", "(f/columns :a #(1.00M))", "true")]
    [InlineData("(f/columns :a #())", "(f/columns :b #() :c #())", "true")]
    [InlineData("(f/columns :a (list (new System.DateOnly 2026 1 2)))", "(f/columns :a (list (new System.DateTime 2026 1 2)))", "false")]
    // A column of any holds each value as it is, and equals a typed column of the same values.
    [InlineData("(f/head (f/columns :a (list 1 \"x\")) 1)", "(f/columns :a #(1))", "true")]
    [InlineData("(f/columns :a (list (list 1 2) nil))", "(f/columns :a (list #(1 2) nil))", "true")]
    public void FramesAreEqualWhereTheirRowsAre(string one, string other, string equal)
    {
        Assert.Equal(equal, Eval($"(= {one} {other})"));
        Assert.Equal(equal, Eval($"(equals {other} {one})"));
    }
}
