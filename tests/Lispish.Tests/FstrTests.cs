using Lispish;

namespace Lispish.Tests;

/// <summary>fstr, which builds a string from forms.</summary>
public class FstrTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(fstr)", "\"\"")]
    [InlineData("(let [name \"Ann\" n 2] (fstr \"Hi \" name \", \" (+ n 1) \" new\" nil))", "\"Hi Ann, 3 new\"")]
    [InlineData("(fstr (:fmt \"N2\" 1234.5) \" \" (:fmt \"F1\" 1/4) \" \" (:pr \"q\"))", "\"1,234.50 0.2 \\\"q\\\"\"")]
    [InlineData("(fstr \"[\" (:left 4 \"a\") (:right 4 \"b\" 1) (:center 4 \"c\") \"]\")", "\"[a     b1 c  ]\"")]
    [InlineData("(fstr \"a\" (:when false (undefined)) (:when true \"b\" \"c\"))", "\"abc\"")]
    [InlineData("(fstr (:if true \"y\" (undefined)) (:if false \"y\") (:if false 1 (:fmt \"D3\" 2)))", "\"y002\"")]
    [InlineData("(fstr (:each [x '(1 2 3)] \"<\" x \">\"))", "\"<1><2><3>\"")]
    [InlineData("(fstr (:each [x '(1 2 3) :sep \", \"] (* x x)))", "\"1, 4, 9\"")]
    [InlineData("(fstr (:each [x nil] x))", "\"\"")]
    [InlineData("(fstr (:lines \"a\" (:each [x '(1 2) :sep \"\\n\"] \"- \" x)))", "\"a\\n- 1\\n- 2\"")]
    // parts nest, and names used by the program are left alone
    [InlineData("(let [x 1 sep 2 str 3] (fstr (:each [row '((1 2) (3)) :sep \"; \"] (:each [x row :sep \",\"] x)) x sep str))",
        "\"1,2; 3123\"")]
    public void Builds(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AnUnknownDirectiveIsAnError() =>
        Assert.Contains("fstr: unknown directive :nope",
            Assert.Throws<EvalException>(() => Eval("(fstr (:nope 1))")).Detail);
}
