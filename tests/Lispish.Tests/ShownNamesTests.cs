namespace Lispish.Tests;

/// <summary>Values, types and library names are shown as the reader knows them, never as .NET or the library does.</summary>
[TestClass(DisableParallelization = true)]
public class ShownNamesTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(str inc)", "\"#<function inc>\"")]
    [InlineData("(str +)", "\"#<builtin +>\"")]
    [InlineData("(str match)", "\"#<macro match>\"")]
    [InlineData("(str (lambda (x) x))", "\"#<function>\"")]
    public void A_function_is_shown_by_name(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void A_static_method_is_named_as_this_call_wrote_it()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(int:Parse \"1\")");
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(System.Int32:Parse \"x\")"));
        Assert.StartsWith("System.Int32:Parse failed", error.Message);
    }

    [Theory]
    [InlineData("(close! {:a 1})", "a Map")]
    [InlineData("(close! #{1})", "a Set")]
    [InlineData("(close! (vector 1))", "a Vector")]
    [InlineData("(close! (atom 1))", "an Atom")]
    [InlineData("(close! (mutable-dict))", "a MutableDictionary")]
    [InlineData("(close! (mutable-set))", "a MutableSet")]
    [InlineData("(close! match)", "a Macro")]
    [InlineData("(+ 1 (chan))", "a Channel")]
    public void Every_value_has_a_type_name(string source, string described)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        Assert.Contains($"this is {described}", DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("(str (mutable-dict (:a 1)))", "\"#<Dictionary {:a 1}>\"")]
    [InlineData("(str (mutable-set 1))", "\"#<HashSet (1)>\"")]
    [InlineData("(str (.Split \"a b\" #\\space))", "\"#<System.String[] (\\\"a\\\" \\\"b\\\")>\"")]
    [InlineData("(str (.Select (list 1) (lambda (x) x)))", "\"#<sequence>\"")]
    public void A_dotnet_collection_is_shown_with_what_it_holds(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(await (<! 5))", "The <! function")]
    [InlineData("(await (>! (chan) nil))", ">!: nil cannot be put")]
    [InlineData("(await (select))", "select needs at least one operation")]
    [InlineData("(<! (go 1))", "Wait for it with await")]
    [InlineData("(imag 1)", "nothing is named imag")]
    public void An_error_names_the_form_that_was_written(string source, string shown)
    {
        using var evaluator = new Evaluator();
        var error = Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(source));
        var rendered = DiagnosticRenderer.Render(error);
        Assert.Contains(shown, rendered);
        Assert.DoesNotContain("%", rendered);
    }

    [Theory]
    [InlineData("exit")]
    [InlineData(",help")]
    [InlineData(",quit")]
    [InlineData(":help")]
    public void The_repl_says_how_to_leave_to_someone_who_asks_as_of_another(string entry)
    {
        var output = new StringWriter();
        Repl.Run(new StringReader(entry + "\n"), output);
        Assert.Contains("To leave, write (exit) or press Ctrl+D.", output.ToString());
    }
}
