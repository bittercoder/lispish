using Lispish;

namespace Lispish.Tests;

public class DotNetStaticMethodTests
{
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(System.Math:Max 3 7)", "7")]
    [InlineData("(System.Math:Abs -2.5)", "2.5")]
    [InlineData("(System.Math:Abs -2.5M)", "2.5M")]
    [InlineData("(System.Math:Sqrt 16)", "4.0")] // an int is accepted where only a double will do
    [InlineData("(System.Math:Max 3 7b)", "7")]
    [InlineData("(System.Int32:Parse \"42\")", "42")]
    [InlineData("(System.Char:IsDigit #\\5)", "true")]
    [InlineData("(System.String:IsNullOrEmpty nil)", "true")]
    [InlineData("(System.String:Join \", \" \"a\" \"b\")", "\"a, b\"")] // params
    [InlineData("(System.String:Format \"{0}-{1}\" 1 :k)", "\"1-:k\"")] // anything is an object
    [InlineData("(System.Convert:ToInt32 \"ff\" 16)", "255")] // a long narrows to an int when it fits
    [InlineData("(Lispish.Tests.MethodFixture:Optional 1)", "11")]
    [InlineData("(Lispish.Tests.MethodFixture:Optional 1 2)", "3")]
    [InlineData("(Lispish.Tests.MethodFixture:Nothing)", "nil")] // void
    [InlineData("(Lispish.Tests.MethodFixture:Same '(1 2))", "(1 2)")]
    [InlineData("(map System.Math:Abs '(-1 2 -3))", "(1 2 3)")] // a method is a function
    [InlineData("(define abs System.Math:Abs) (abs -4)", "4")]
    [InlineData("System.Math:Abs", "#<builtin System.Math:Abs>")]
    public void Calls(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("No System.Math:Sqrt method takes (\"4\")", "(System.Math:Sqrt \"4\")")]
    [InlineData("No System.Math:Sqrt method takes ()", "(System.Math:Sqrt)")]
    [InlineData("No Lispish.Tests.MethodFixture:Small method takes (300)", "(Lispish.Tests.MethodFixture:Small 300)")]
    [InlineData("Lispish.Tests.MethodFixture:Either is ambiguous for (nil)", "(Lispish.Tests.MethodFixture:Either nil)")]
    [InlineData("Lispish.Tests.MethodFixture:Fail failed: it broke", "(Lispish.Tests.MethodFixture:Fail)")]
    public void Errors(string message, string source) => Fails(message, source);
}

public static class MethodFixture
{
    public static int Optional(int a, int b = 10) => a + b;
    public static void Nothing() { }
    public static object Same(object x) => x;
    public static int Small(byte x) => x;
    public static int Either(string? x) => 1;
    public static int Either(int[]? x) => 2;
    public static void Fail() => throw new InvalidOperationException("it broke");
}
