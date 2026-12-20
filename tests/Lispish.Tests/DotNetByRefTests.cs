using Lispish;

namespace Lispish.Tests;

public class DotNetByRefTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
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
    // out parameters are left out of the call, and come back after the return value
    [InlineData("(System.Int32:TryParse \"42\")", "(true 42)")]
    [InlineData("(System.Int32:TryParse \"x\")", "(false 0)")]
    [InlineData("(map System.Int32:TryParse '(\"1\" \"2\"))", "((true 1) (true 2))")]
    [InlineData("(define d (new System.Collections.Generic.Dictionary<System.String,System.String>)) "
        + "(set! (.Item d \"a\") \"b\") (list (.TryGetValue d \"a\") (.TryGetValue d \"z\"))",
        "((true \"b\") (false nil))")]
    [InlineData("(Lispish.Tests.ByRefFixture:Two 5)", "(6 7)")] // a void method gives only the outputs
    [InlineData("(Lispish.Tests.ByRefFixture:Middle 1 2)", "(\"ok\" 3 -1)")]
    // ref parameters are passed in, and their new values come back
    [InlineData("(System.Threading.Interlocked:Increment 5)", "(6 6)")]
    [InlineData("(Lispish.Tests.ByRefFixture:Swap 1 2)", "(2 1)")]
    // in parameters are only passed in
    [InlineData("(Lispish.Tests.ByRefFixture:ReadOnly 4)", "4")]
    // an overload with nothing to give back is preferred
    [InlineData("(Lispish.Tests.ByRefFixture:Both 1)", "\"plain\"")]
    [InlineData("(.Value (new Lispish.Tests.ByRefFixture 1))", "1")]
    [InlineData("(new Lispish.Tests.ByRefFixture \"s\")", "(#<Lispish.Tests.ByRefFixture> 1)")]
    public void Calls(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("No System.Int32:TryParse method takes (\"1\" 2 3 4 5)", "(System.Int32:TryParse \"1\" 2 3 4 5)")]
    [InlineData("No Lispish.Tests.ByRefFixture:Swap method takes (1)", "(Lispish.Tests.ByRefFixture:Swap 1)")]
    public void Errors(string message, string source) => Fails(message, source);
}

public class ByRefFixture
{
    public int Value { get; }
    public ByRefFixture(int value) => Value = value;
    public ByRefFixture(string text, out int length) => length = text.Length;

    public static void Two(int x, out int a, out int b) => (a, b) = (x + 1, x + 2);

    public static string Middle(int x, out int sum, int y, out int difference)
    {
        (sum, difference) = (x + y, x - y);
        return "ok";
    }

    public static void Swap(ref int a, ref int b) => (a, b) = (b, a);
    public static int ReadOnly(in int x) => x;
    public static string Both(int x) => "plain";
    public static string Both(int x, out int y)
    {
        y = x;
        return "out";
    }
}

public class DotNetReflectByRefTests
{
    private static string Eval(string source)
    {
        using var own = new Evaluator();
        return own.Eval(Parser.ParseAll(source)[0]).ToSyntax();
    }

    [Theory]
    [InlineData("Two", "(#<method (Two System.Int32 out System.Int32 out System.Int32) System.Void>)")]
    [InlineData("Swap", "(#<method (Swap ref System.Int32 ref System.Int32) System.Void>)")]
    [InlineData("ReadOnly", "(#<method (ReadOnly in System.Int32) System.Int32>)")]
    public void ShowsHowParametersArePassed(string method, string expected) =>
        Assert.Equal(expected, Eval($"(reflect Lispish.Tests.ByRefFixture :match \"{method}\")"));

    [Fact]
    public void TheModeIsPartOfTheParameter()
    {
        using var own = new Evaluator();
        Assert.Equal(
        "((x System.Int32) (a System.Int32 :out) (b System.Int32 :out))",
        own.Eval(Parser.ParseAll(
            "(dotnet-member-params (first (reflect Lispish.Tests.ByRefFixture :match \"Two\")))")[0]).ToSyntax());
    }
}
