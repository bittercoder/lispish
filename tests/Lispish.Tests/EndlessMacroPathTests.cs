namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class EndlessMacroPathTests
{
    private const string Frame = "(require lispish.frames :as f) (def d (f/from [{:a 1}])) ";

    [Theory]
    [InlineData("(defmacro m [x] `(m ~x)) " + Frame + "(f/with d :b (m :a))")]
    [InlineData("(defmacro m [x] `(+ 1 (m ~x))) " + Frame + "(f/with d :b (m :a))")]
    [InlineData("(defmacro m [] '(m)) (macroexpand '(m))")]
    [InlineData("(defmacro m [] '(m)) (macroexpand-all '(m))")]
    [InlineData("(defmacro m [] '(+ 1 (m))) (macroexpand-all '(m))")]
    [InlineData("(defmacro m [x] `(m ~x)) (m (await (System.Threading.Tasks.Task:FromResult 1)))")]
    // Took over a minute in a Release build, while the stack filled.
    [InlineData("(defmacro m [x] `(+ 1 (m ~x))) (defn f [] (+ 1 (m 2))) (f)")]
    public async Task The_macro_that_does_not_end_is_named(string source)
    {
        using var evaluator = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(() => evaluator.EvalAllAsync(source));
        Assert.StartsWith("Macro expansion of m does not end", error.Message);
    }

    [Fact]
    public void A_column_may_be_made_by_a_macro_that_ends()
    {
        using var evaluator = new Evaluator();
        var value = evaluator.EvalAll(
            "(defmacro add [n x] (if (= n 0) x `(add ~(- n 1) (+ 1 ~x)))) " + Frame
            + "(f/column (f/with d :b (add 50 :a)) :b)");
        Assert.Contains("51", value!.ToString());
    }
}
