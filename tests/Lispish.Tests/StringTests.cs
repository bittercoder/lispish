using Lispish;

namespace Lispish.Tests;

/// <summary>str, join and the printing functions, which are written in Lispish in lib/core.</summary>
// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public class StringTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(str)", "\"\"")]
    [InlineData("(str nil)", "\"\"")]
    [InlineData("(str \"a\" 1 #\\b :k 'sym)", "\"a1b:ksym\"")]
    [InlineData("(str true \" \" false)", "\"true false\"")]
    [InlineData("(str 1.5 \" \" 2.5M \" \" 0.5f \" \" 1/2 \" \" 3N)", "\"1.5 2.5 0.5 1/2 3\"")]
    [InlineData("(str '(1 \"a\"))", "\"(1 \\\"a\\\")\"")]
    [InlineData("(str (map identity '(1 2)))", "\"(1 2)\"")]
    [InlineData("(defrecord point (x)) (str (point 1))", "\"#<point :x 1>\"")]
    // a program can say how its own types are shown
    [InlineData("(defrecord point (x)) (defmethod to-str ((p point)) (str \"@\" (point-x p))) (str \"at \" (point 1))",
        "\"at @1\"")]
    public void Str(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(join '(1 2 3))", "\"123\"")]
    [InlineData("(join \", \" '(1 nil true))", "\"1, , true\"")]
    [InlineData("(join \", \" '())", "\"\"")]
    [InlineData("(join #\\- (map identity '(\"a\")))", "\"a\"")]
    [InlineData("(join \", \" nil)", "\"\"")]
    public void Join(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void Printing()
    {
        var output = new StringWriter();
        var before = Console.Out;
        Console.SetOut(output);
        try
        {
            Assert.Equal("nil", Eval("(print \"a\" 1) (println) (println \"b\" nil 2)"));
        }
        finally
        {
            Console.SetOut(before);
        }

        Assert.Equal("a 1\nb nil 2\n", output.ToString().ReplaceLineEndings("\n"));
    }
}
