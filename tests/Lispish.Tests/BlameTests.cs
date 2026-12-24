using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class BlameTests
{
    private static EvalException Fails(string source)
    {
        using var own = new Evaluator();
        return Assert.Throws<EvalException>(() => own.EvalAll(source));
    }

    // Where the underline starts, and what is written under it.
    private static void Blames(string source, int line, int column, string? label)
    {
        var diagnostic = Fails(source).Diagnostic;
        Assert.Equal("Type mismatch", diagnostic.Title);
        Assert.Equal((line, column, label),
            (diagnostic.Primary!.At.Line, diagnostic.Primary.At.Column, diagnostic.Primary.Text));
    }

    [Fact]
    public void The_argument_is_underlined_on_the_calling_line_not_where_its_value_was_made()
    {
        var source = "(defrecord Order (id total))\n(define value (Order 1 2))\n(define x value)\n(+ 100 x)";
        var error = Fails(source);
        Assert.Equal("+: not a number: #<Order :id 1 :total 2> (line 4, column 8)", error.Message);
        Assert.Equal(
            """
            error: Type mismatch
              ┌─ input:4:8
              │
            4 │ (+ 100 x)
              │        ^ this is an Order

            The + function expects arguments of this type:

                Number

            But this argument has this value:

                #<Order :id 1 :total 2>
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
    }

    [Theory]
    // arithmetic, by either route
    [InlineData("(+ \"a\" 1)", 4, "this is a String")]
    [InlineData("(+ 1 2 :k)", 8, "this is a Keyword")]
    [InlineData("(* \"a\")", 4, "this is a String")]
    [InlineData("(- \"a\")", 4, "this is a String")]
    [InlineData("(/ \"a\")", 4, "this is a String")]
    [InlineData("(- 5 2 nil)", 8, "this is nil")]
    // conversions
    [InlineData("(double \"1\")", 9, "this is a String")]
    [InlineData("(int true)", 6, "this is a Boolean")]
    // comparisons
    [InlineData("(< 1 \"a\")", 6, "this is a String")]
    [InlineData("(< 1 2 \"a\")", 8, "this is a String")]
    [InlineData("(< \"a\" 1)", 4, "this is a String")]
    [InlineData("(= 1 1 :a)", 8, "this is a Keyword")]
    [InlineData("(/= 1 2 \"a\")", 9, "this is a String")]
    // lists and sequences
    [InlineData("(cons 1 2)", 9, "this is an Integer")]
    [InlineData("(first 5)", 8, "this is an Integer")]
    [InlineData("(rest :a)", 7, "this is a Keyword")]
    [InlineData("(empty? 1.5)", 9, "this is a Double")]
    [InlineData("(take \"2\" (list))", 7, "this is a String")]
    [InlineData("(drop 2 3)", 9, "this is an Integer")]
    [InlineData("(map 1 (list))", 6, "this is an Integer")]
    [InlineData("(filter first 5)", 15, "this is an Integer")]
    [InlineData("(apply 1 (list))", 8, "this is an Integer")]
    [InlineData("(apply + 1)", 10, "this is an Integer")]
    [InlineData("(satisfies? 1 2)", 13, "this is an Integer")]
    // mutable-dict and mutable-set
    [InlineData("(mutable-set System.Int32 1 \"a\")", 29, "this is a String")]
    [InlineData("(mutable-dict (System.String System.Int32) (\"a\" :b))", 49, "this is a Keyword")]
    public void The_argument_at_fault_is_underlined(string source, int column, string label) =>
        Blames(source, 1, column, label);

    [Fact]
    public void Record_accessors_name_the_record_they_expect()
    {
        var error = Fails("(defrecord Order (id))\n(Order-id 5)");
        Assert.Equal("Order", error.Diagnostic.Expected);
        Assert.Equal("5", error.Diagnostic.Actual);
        Assert.Equal((2, 11), (error.Position.Line, error.Position.Column));
    }

    [Theory]
    [InlineData("(apply + (list 1 \"a\"))")]
    [InlineData("(apply + 1 (list \"a\"))")]
    [InlineData("(apply first (list 5))")]
    [InlineData("(first (map first (list 5)))", 8)]
    public void A_call_with_no_matching_expression_is_underlined_whole(string source, int column = 1)
    {
        var diagnostic = Fails(source).Diagnostic;
        Assert.Equal((column, null), (diagnostic.Primary!.At.Column, diagnostic.Primary.Text));
        Assert.Equal("But it was given this value:", diagnostic.ActualIntro);
        Assert.NotNull(diagnostic.Actual);
    }

    [Fact]
    public void An_error_from_a_core_function_underlines_what_the_call_was_given()
    {
        var error = Fails("(define x 5)\n(second x)");
        Assert.Equal((2, 9), (error.Position.Line, error.Position.Column));
        Assert.Equal("5", error.Diagnostic.Actual);
    }

    [Fact]
    public void A_call_made_by_a_macro_blames_what_was_written_or_else_the_macro_call()
    {
        Blames("(defmacro inc (x) `(+ ,x 1))\n(inc :a)", 2, 6, "this is a Keyword");
        var error = Fails("(defmacro bad () `(+ :a 1))\n(bad)");
        Assert.Equal((2, 1), (error.Position.Line, error.Position.Column));
        Assert.EndsWith("(in expansion of bad)", error.Diagnostic.Title);
    }

    [Theory]
    [InlineData("(+ (await (System.Threading.Tasks.Task:FromResult 1))\n   x)", 2, 4)]
    [InlineData("(first (do (await (System.Threading.Tasks.Task:Delay 1))\n x))", 1, 8)]
    [InlineData("(await (System.Threading.Tasks.Task:Delay 1))\n  (await (first\n x))", 3, 2)]
    [InlineData("(mutable-set System.Int32 (await (System.Threading.Tasks.Task:FromResult 1))\n x)", 2, 2)]
    public async Task Code_that_awaits_blames_the_argument_too(string body, int line, int column)
    {
        var source = $"(define x \"a\")\n(define-async (f)\n{body})\n(await (f))";
        using var own = new Evaluator();
        var inner = await Assert.ThrowsAsync<EvalException>(() => own.EvalAllAsync(source));
        Assert.Equal("Type mismatch", inner.Diagnostic.Title);
        Assert.Equal((line + 2, column), (inner.Position.Line, inner.Position.Column));
    }
}
