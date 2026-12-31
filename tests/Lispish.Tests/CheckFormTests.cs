namespace Lispish.Tests;

/// <summary>(check form) and (infer expression), which answer without running what they are given.</summary>
public sealed class CheckFormTests
{
    private const string Session = """
        (defenum Colour :red :green)
        (defn paint [(colour :type Colour) &key (coats 1 :type Integer)] (throw "ran"))
        (def total 3)

        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Session);
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Fact]
    public void Check_gives_what_check_would_report_of_a_form()
    {
        Assert.Equal("\"Unknown colour\"", Eval("(:title (first (check (paint :gren))))"));
        Assert.Equal("\"paint has no such colour\"", Eval("(:message (first (check (paint :gren))))"));
        Assert.Equal(":green", Eval("(:meant (first (check (paint :gren))))"));
    }

    [Theory]
    [InlineData("(check (paint :red :coat 2))", "Unknown keyword")]
    [InlineData("(check (paint))", "Wrong number of arguments")]
    [InlineData("(check (paint total))", "")]
    [InlineData("(check (paint :red :coats \"two\"))", "Wrong type")]
    [InlineData("(check (fn [paint] (paint :gren)))", "")]
    [InlineData("(do (defmacro with-name [n body] `(let [~n 1] ~body)) (check (with-name y (+ y 1))))", "")]
    [InlineData("(check (mystery 1))", "'mystery' is not defined")]
    public void Check_finds_what_the_session_defines(string source, string title)
    {
        var found = Eval(source);
        if (title.Length == 0) Assert.Equal("()", found);
        else Assert.Contains($":title \"{title}\"", found);
    }

    [Theory]
    [InlineData("(infer 1)", "{:type Integer :knowledge :known}")]
    [InlineData("(infer \"a\")", "{:type String :knowledge :known}")]
    [InlineData("(infer [1 2])", "{:type Vector :knowledge :known}")]
    [InlineData("(infer total)", "{:type Integer :knowledge :known}")]
    [InlineData("(infer (paint :red))", "{:type Any :knowledge :unknown :because \"paint does not say what it returns\"}")]
    [InlineData("(infer nothing-here)", "{:type Any :knowledge :unknown :because \"nothing-here is not defined\"}")]
    [InlineData("(infer (.Length \"abc\"))", "{:type Any :knowledge :unknown :because \"what a .NET member gives is not known\"}")]
    [InlineData("(infer (System.Math:Abs -1))", "{:type Any :knowledge :unknown :because \"what a .NET member gives is not known\"}")]
    public void Infer_says_what_type_an_expression_would_give(string source, string expected) =>
        Assert.Equal("true", Eval($"(= {source} {expected.Replace("Integer", "(quote Integer)").Replace("String", "(quote String)").Replace("Vector", "(quote Vector)").Replace("Any", "(quote Any)")})"));
}
