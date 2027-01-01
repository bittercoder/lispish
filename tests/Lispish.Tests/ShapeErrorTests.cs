using Lispish;

namespace Lispish.Tests;

// A special form or a built-in with a part missing, to spare or of the wrong kind says which, at the part.
[TestClass(DisableParallelization = true)]
public sealed class ShapeErrorTests
{
    private static string Shown(string source)
    {
        using var own = new Evaluator();
        return DiagnosticRenderer.Render(Assert.Throws<EvalException>(() => own.EvalAll(source)));
    }

    [Fact]
    public void A_missing_argument_of_a_built_in_is_named() => Assert.Equal(
        """
        error: Wrong number of arguments
          ┌─ input:1:1
          │
        1 │ (send 5)
          │ ^^^^^^^^ send needs a message too

        send is written:

            (send pid message & args)

        For example: (send worker :go)
        """.ReplaceLineEndings("\n"),
        Shown("(send 5)"));

    [Theory]
    [InlineData("(spawn 5)", 8, "this is an Integer")]
    [InlineData("(send 5 :hi)", 7, "this is an Integer")]
    [InlineData("(defn-async f [] (exit 5 :x))\n(await (f))", 24, "this is an Integer")]
    [InlineData("(link 5)", 7, "this is an Integer")]
    [InlineData("(register \"a\" nil)", 11, "this is a String")]
    public void An_argument_of_the_wrong_kind_is_underlined(string source, int column, string label)
    {
        using var own = new Evaluator();
        var diagnostic = Assert.Throws<EvalException>(() => own.EvalAll(source)).Diagnostic;
        Assert.Equal((column, label), (diagnostic.Primary!.At.Column, diagnostic.Primary.Text));
    }

    [Theory]
    [InlineData("(fn x x)", 5, "this is not a vector of parameters")]
    [InlineData("(def 5 1)", 6, "this is not a name")]
    [InlineData("(quote one two)", 12, "this is one more than quote takes")]
    [InlineData("(if true 1 2 3)", 14, "this is one more than if takes")]
    [InlineData("(def x 1 2)", 10, "this is one more than def takes")]
    [InlineData("(new 5)", 6, "this is not a type")]
    [InlineData("(try 1 (catch e 2))", 15, "catch needs a type here, then a name")]
    [InlineData("(defrecord book title)", 17, "this is not a vector of fields")]
    [InlineData("(cond true 1 2)", 14, "this test has no result")]
    public void The_wrong_part_of_a_special_form_is_underlined(string source, int column, string label)
    {
        using var own = new Evaluator();
        var diagnostic = Assert.Throws<EvalException>(() => own.EvalAll(source)).Diagnostic;
        Assert.Equal((column, label), (diagnostic.Primary!.At.Column, diagnostic.Primary.Text));
    }

    [Theory]
    [InlineData("(let)")]
    [InlineData("(def x)")]
    [InlineData("(timeout)")]
    [InlineData("(apply send (list 1))")]
    [InlineData("(require)")]
    public void What_is_missing_is_said_and_how_it_is_written(string source)
    {
        using var own = new Evaluator();
        var diagnostic = Assert.Throws<EvalException>(() => own.EvalAll(source)).Diagnostic;
        Assert.NotNull(diagnostic.Primary!.Text);
        Assert.NotNull(diagnostic.Expected);
    }

    [Fact]
    public void A_method_whose_body_gives_another_type_is_shown_at_what_gave_it()
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(
            () => own.EvalAll("(defclass Meter (method Read [this] int\n  \"low\"))\n(.Read (new Meter))"));
        var diagnostic = error.Diagnostic;
        Assert.Equal((2, 3, "this gives a String"),
            (diagnostic.Primary!.At.Line, diagnostic.Primary.At.Column, diagnostic.Primary.Text));
        Assert.Equal("Read returns Integer, but its body gave \"low\"", error.Detail);
    }

    [Theory]
    [InlineData("(flow/start 5)")]
    [InlineData("(flow/run 5)")]
    [InlineData("(flow/validate 5)")]
    [InlineData("(flow/add-node 5 (quote a) 5)")]
    public void A_flow_function_says_it_needs_a_graph(string source) =>
        Assert.Contains("a flow graph", Shown(source));

    [Theory]
    [InlineData("(select)")]
    [InlineData("(match 3 1 :one)")]
    [InlineData("(receive :a)")]
    public void A_form_of_the_core_library_is_not_called_an_expansion(string source)
    {
        using var own = new Evaluator();
        var error = Assert.ThrowsAny<EvalException>(
            () => own.EvalAll($"(defn-async f [] {source})\n(.GetAwaiter.GetResult (f))"));
        Assert.DoesNotContain("expansion", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void Center_is_blamed_for_its_own_width() => Assert.Contains("The center function", Shown("(center -10 \"a\")"));

    [Theory]
    [InlineData("(expect (and {:age Integer} (where {:name String} (fn [x] true) \"any\")) {:name \"a\" :age \"x\"})")]
    [InlineData("(deftype P {:age Integer})\n(expect (and P (where P (fn [x] true) \"any\")) {:age \"x\"})")]
    [InlineData("(expect (where (and {:age Integer} (Map Keyword Any)) (fn [x] true) \"any\") {:age \"x\"})")]
    public void A_shape_inside_and_or_where_names_the_key_that_differs(string source)
    {
        using var own = new Evaluator();
        Assert.StartsWith("expect: key :age of the value must be Integer",
            Assert.Throws<EvalException>(() => own.EvalAll(source)).Message);
    }
}
