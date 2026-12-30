using Lispish;

namespace Lispish.Tests;

/// <summary><c>&amp;optional</c> and <c>&amp;key</c> give a function optional and named parameters.</summary>
public class OptionalKeyParameterTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(defn f [a &optional b] (list a b)) (f 1)", "(1 nil)")]
    [InlineData("(defn f [a &optional b] (list a b)) (f 1 2)", "(1 2)")]
    [InlineData("(defn f [a &optional (b 10)] (list a b)) (f 1)", "(1 10)")]
    [InlineData("(defn f [a &optional (b 10)] (list a b)) (f 1 2)", "(1 2)")]
    [InlineData("(defn f [a &optional (b (+ a 1)) (c (* b 2))] (list a b c)) (f 1)", "(1 2 4)")]
    [InlineData("(defn f [a &optional (b (+ a 1)) (c (* b 2))] (list a b c)) (f 1 5)", "(1 5 10)")]
    [InlineData("((fn [&optional (x 3)] x))", "3")]
    [InlineData("(defn f [&optional a & more] (list a more)) (f 1 2 3)", "(1 (2 3))")]
    [InlineData("(defn f [&optional a & more] (list a more)) (f)", "(nil ())")]
    [InlineData("(defn f [&key a b] (list a b)) (f)", "(nil nil)")]
    [InlineData("(defn f [&key a b] (list a b)) (f :b 2 :a 1)", "(1 2)")]
    [InlineData("(defn f [&key (a 1) (b (+ a 1))] (list a b)) (f)", "(1 2)")]
    [InlineData("(defn f [&key (a 1) (b (+ a 1))] (list a b)) (f :a 5)", "(5 6)")]
    [InlineData("(defn f [x &key (a 1)] (list x a)) (f 0 :a 9)", "(0 9)")]
    [InlineData("(defn f [x &optional y &key z] (list x y z)) (f 0 1 :z 2)", "(0 1 2)")]
    [InlineData("(defn f [&key a] a) (f :a nil)", "nil")]
    [InlineData("(defn f [&key (a 1)] a) (f :a nil)", "nil")]
    [InlineData("(defn f [&optional (b 10)] b) (apply f '(4))", "4")]
    [InlineData("(defn f [x & options &key a] (list x a options)) (f 0 :a 1)", "(0 1 (:a 1))")]
    [InlineData("(defn f [& options &key (a 2)] (list a options)) (f)", "(2 ())")]
    [InlineData("(defn f [& options &key a] (list a options)) (apply f '(:a nil))", "(nil (:a nil))")]
    public void BindsTheArguments(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(defn f [a &optional b] a) (f)", "The function f takes 1 to 2 argument(s) but was given 0")]
    [InlineData("(defn f [a &optional b] a) (f 1 2 3)", "The function f takes 1 to 2 argument(s) but was given 3")]
    [InlineData("(defn f [a &key b] a) (f)", "The function f takes at least 1 argument(s) but was given 0")]
    [InlineData("(defn f [&key a] a) (f :b 1)", "f: unknown keyword :b; it takes :a")]
    [InlineData("(defn f [&key a] a) (f :a)", "f: :a has no value")]
    [InlineData("(defn f [& options &key a] a) (f :b 1)", "f: unknown keyword :b; it takes :a")]
    [InlineData("(defn f [&key a] a) (f 1 2)", "f: expected a keyword, got 1")]
    [InlineData("(defn f [&key a] a) (f :a 1 :a 2)", "f: keyword :a given twice")]
    [InlineData("(fn [a &optional] a)", "&optional must be followed by a parameter")]
    [InlineData("(fn [&key] 1)", "&key must be followed by a parameter")]
    [InlineData("(fn [&optional a &optional b] a)", "Duplicate &optional")]
    [InlineData("(fn [&key a &optional b] a)", "&optional must come before & and &key")]
    [InlineData("(fn [&key a & b] a)", "& must come before &key")]
    [InlineData("(fn [& b c &key a] a)", "& must be followed by exactly one parameter name")]
    [InlineData("(fn [a &rest b] a)", "Unknown parameter marker: &rest")]
    [InlineData("(fn [&aux b] 1)", "Unknown parameter marker: &aux")]
    [InlineData("(fn [&optional (a 1 2)] a)", "A parameter with a default must be (name default)")]
    [InlineData("(fn [a (b 1)] a)", "Parameters must be symbols, got (b 1)")]
    [InlineData("(fn [&optional a a] a)", "Duplicate parameter: a")]
    [InlineData("(defmacro m [a &optional b] a)", "Unknown parameter marker: &optional")]
    [InlineData("(defgeneric g [a &optional b])", "Unknown parameter marker: &optional")]
    public void ReportsMistakes(string source, string message) =>
        Assert.Equal(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);
}
