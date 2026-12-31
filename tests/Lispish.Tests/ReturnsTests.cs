namespace Lispish.Tests;

public class ReturnsTests
{
    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData("(defn f [x] :returns Int32 x) (f 1)", "1")]
    [InlineData("(defn f \"doc\" [x] :returns Int32 x) (f 1)", "1")]
    [InlineData("(defn f [x] :returns Int32 \"doc\" x) (f 1)", "1")]
    [InlineData("((fn [x] :returns (or String nil) x) nil)", "nil")]
    [InlineData("(defn-async f [x] :returns Integer x) (await (f 2))", "2")]
    [InlineData("(defn f [n] :returns Integer (if (> n 0) (recur (- n 1)) n)) (f 100000)", "0")]
    [InlineData("(defn f [n] :returns Integer (if (> n 0) (f (- n 1)) n)) (f 100000)", "0")]
    [InlineData("(defmacro m [x] :returns Integer x) (m (+ 1 2))", "3")]
    [InlineData("(defmacro m [n] :returns Symbol `(def ~n 1)) (m a) a", "1")]
    [InlineData("(defn f [] :returns) (f)", ":returns")]
    public void A_result_that_fits_is_given(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn f [x] :returns Int32 x) (f \"a\")", "f: the result must be Int32, but is \"a\", a String")]
    [InlineData("(map (fn [x] :returns Boolean x) (list 1))", "the function: the result must be Boolean, but is 1, an Integer")]
    [InlineData("(defn g [] \"a\") (defn f [] :returns Int32 (g)) (f)", "f: the result must be Int32, but is \"a\", a String")]
    [InlineData("(defn f [n] :returns Integer (if (> n 0) (g (- n 1)) n)) (defn g [n] (if (> n 0) (f (- n 1)) \"x\")) (f 1001)", "f: the result must be Integer, but is \"x\", a String")]
    [InlineData("(defn-async f [] :returns Int32 \"a\") (await (f))", "f: the result must be Int32, but is \"a\", a String")]
    [InlineData("(defn-async g [] \"a\") (defn-async f [] :returns Int32 (await (g))) (await (f))", "f: the result must be Int32, but is \"a\", a String")]
    [InlineData("(defn-async g [] :returns Int32 \"a\") (defn-async f [] (await (g))) (await (f))", "g: the result must be Int32, but is \"a\", a String")]
    [InlineData("(defmacro m [] :returns Integer \"a\") (m)", "m: the result must be Integer, but is \"a\", a String (in expansion of m)")]
    public void A_result_that_does_not_fit_fails(string code, string message) => Assert.Equal(message, Fails(code));

    [Theory]
    [InlineData("(defn f [x] :returns Int32 x)", "Int32", "known")]
    [InlineData("(defn-async f [] :returns (List String) (list))", "(List String)", "known")]
    [InlineData("(defn f [x] :returns (where Integer even? \"even\") x)", "(where Integer even? \\\"even\\\")", "checked")]
    [InlineData("(defmacro f [] :returns Integer 1)", "Integer", "known")]
    public void A_signature_says_what_is_returned(string code, string result, string knowledge) =>
        Assert.Equal($"(\"{result}\" :{knowledge} nil)",
            Run(code + " (let [s (first (signature f))] (list (:result s) (:knowledge s) (:reason s)))"));

    [Fact]
    public void A_signature_says_why_a_result_is_unknown() => Assert.Equal("\"f does not say what it returns\"",
        Run("(defn f [x] x) (:reason (first (signature f)))"));

    [Theory]
    [InlineData("(defn f [] :returns (List String) (list)) (infer (f))", "{:knowledge :known :type (List String)}")]
    [InlineData("(infer (inc 1))", "{:knowledge :known :type Number}")]
    public void Infer_reads_a_declared_result(string code, string expected) =>
        Assert.Equal("true", Run(code.Replace("(infer", "(def r (infer") + $") (= r (quote {expected}))"));
}
