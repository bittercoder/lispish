namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class BindingVectorTests
{
    private static string Eval(string text)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(text).ToSyntax();
    }

    [Theory]
    [InlineData("(let [x 1 y (+ x 1)] y)", "2")]
    [InlineData("(let [] 1)", "1")]
    [InlineData("(using [r (new System.IO.StringReader \"a\")] (.ReadLine r))", "\"a\"")]
    [InlineData("(if-let [x 1] x 0)", "1")]
    [InlineData("(when-let [x 1] x)", "1")]
    [InlineData("(def a (atom 0)) (doseq [x [1 2 3]] (swap! a + x)) @a", "6")]
    [InlineData("(def a (atom 0)) (dotimes [i 4] (swap! a + i)) @a", "6")]
    [InlineData("(dotimes [i 4 i] i)", "4")]
    [InlineData("(def c (chan 3)) (>! c 1) (close! c) (def a (atom 0)) (doseq-chan [x c] (swap! a + x)) @a", "1")]
    [InlineData("(define-async (f) (let [x (await (System.Threading.Tasks.Task:FromResult 1))] x)) (.Result (f))", "1")]
    [InlineData("(define-async (f) (using [r (new System.IO.StringReader \"a\")] (await (System.Threading.Tasks.Task:FromResult (.ReadLine r))))) (.Result (f))", "\"a\"")]
    [InlineData("(define-async (f) (doseq [x [(await (System.Threading.Tasks.Task:FromResult 1))]] x)) (.Result (f))", "nil")]
    public void BindingsMayBeAVector(string code, string result) => Assert.Equal(result, Eval(code));

    [Theory]
    [InlineData("(let [x (await (System.Threading.Tasks.Task:FromResult 1))] x)", "1")]
    [InlineData("(list [(let [x (await (System.Threading.Tasks.Task:FromResult 1))] x)])", "([1])")]
    public void TheTopLevelAwaitsInABindingVector(string code, string result) => Assert.Equal(result, Eval(code));

    [Theory]
    [InlineData("((lambda [a b] (+ a b)) 1 2)", "3")]
    [InlineData("((=> [a b] (+ a b)) 1 2)", "3")]
    [InlineData("((=> x (+ x 1)) 1)", "2")]
    [InlineData("(.Result ((async-lambda [a] a) 4))", "4")]
    [InlineData("(define-async (f) (await ((fn-async [a] a) 4))) (.Result (f))", "4")]
    public void ParametersMayBeAVector(string code, string result) => Assert.Equal(result, Eval(code));

    [Theory]
    [InlineData("(defmacro twice [x] `(let [y# ~x] (+ y# y#))) (twice 2)", "4")]
    [InlineData("(defmacro bind [name value & body] `(let [~name ~value] ~@body)) (bind a 1 a)", "1")]
    [InlineData("(defmacro m [] 1) (let [m (fn [] 2)] (m))", "2")]
    [InlineData("(defmacro m [] 1) (macroexpand-all '(let [a (m)] a))", "(let [a 1] a)")]
    [InlineData("(defmacro m [] 1) (define (f) (let [a (m)] a)) (f)", "1")]
    public void VectorsWorkWithMacros(string code, string result) => Assert.Equal(result, Eval(code));

    [Theory]
    [InlineData("(let [(x 1) (y 2)] x)")]
    [InlineData("(let ((x 1) (y 2)) x)")]
    public void PairsAreCorrectedToOneVector(string code)
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(code));
        var rendered = DiagnosticRenderer.Render(error);

        Assert.Contains("\n    (let [x 1 y 2] x)", rendered);
    }

    [Fact]
    public void AShapeMayWriteItsBindingListAsAVector() => Assert.Equal(
        "3",
        Eval(
            """
            (defmacro with-one [[name value] & body]
              (declare (shape [(:name name) (:outside value)] & body
                              (:example (with-one [a 1] a))))
              `(let [~name ~value] ~@body))
            (with-one [a 3] a)
            """));

    [Fact]
    public void AShapeWrittenWithVectorsIsShownWithThem()
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(
            """
            (defmacro with-one [[name value] & body]
              (declare (shape [(:name name) (:outside value)] & body
                              (:example (with-one [a 1] a))))
              `(let [~name ~value] ~@body))
            (with-one [a] a)
            """));
        var rendered = DiagnosticRenderer.Render(error);

        Assert.Contains("value is missing from [name value]", rendered);
        Assert.Contains("(with-one [name value] [body...])", rendered);
        Assert.Contains("For example: (with-one [a 1] a)", rendered);
    }

    [Fact]
    public void TheReferenceReadsANestedVectorPatternOfAMacro()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defmacro with-one [[name value] & body] `(let [~name ~value] ~@body))");

        var entry = evaluator.Reference().Single(e => e.Name == "with-one");

        Assert.Equal("(with-one [name value] & body)", entry.Signature);
        Assert.Equal("(let [name value] body-1 body-2)", entry.Expansion);
    }
}
