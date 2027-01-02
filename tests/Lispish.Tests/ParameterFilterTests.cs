using Lispish.LanguageServer;
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

/// <summary>Which arguments :strict and :filter let into a parameter or a record field.</summary>
public class ParameterFilterTests
{
    private const string Area = "(defn area [(w :type Double :strict true)] w) (defrecord Box [(side :type Double :filter [:exact :derived])]) ";

    private static List<string> Errors(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", "(language :types :strict)\n" + code)
            .Where(f => f.Severity == 1).Select(f => f.Whole?.Text ?? f.Message)
    ];

    [Theory]
    [InlineData("(area 1.5)", "1.5")]
    [InlineData("(:side (Box 2.5))", "2.5")]
    [InlineData("(defn f [(w :type Double :strict false)] w) (f 1)", "1.0")]
    [InlineData("(defn f [(w :type Double :filter :converted)] w) (f 1)", "1.0")]
    [InlineData("(defn f [(s :type System.IO.Stream :filter :derived)] true) (f (new System.IO.MemoryStream))", "true")]
    [InlineData("(defn f [(s :type System.IO.MemoryStream :filter :exact)] true) (f (new System.IO.MemoryStream))", "true")]
    [InlineData("(defn f [(s :type (or Double nil) :filter :exact)] s) (f nil)", "nil")]
    [InlineData("(defunion Shape (Circle (r :type Double :strict true))) (:r (Circle 1.5))", "1.5")]
    public void What_the_filter_lets_in_is_taken(string source, string expected) => Assert.Equal(expected, Eval(Area + source));

    [Theory]
    [InlineData("(area 1)")]
    [InlineData("(Box 1)")]
    [InlineData("(with (Box 1.5) :side 2)")]
    [InlineData("(defn f [&optional (w 1.0 :type Double :strict true)] w) (f 2)")]
    [InlineData("(defn f [&key (w 1.0 :type Double :strict true)] w) (f :w 2)")]
    [InlineData("(defn f [& (w :type Double :strict true)] w) (f 1.0 2)")]
    [InlineData("(defunion Shape (Circle (r :type Double :strict true))) (Circle 1)")]
    [InlineData("(defunion Tree<A> (Leaf (v :type A)) (Num (n :type Double :strict true))) (Num 1)")]
    [InlineData("(defn f [(d :type System.DayOfWeek :strict true)] d) (f :monday)")]
    public void A_converted_argument_is_refused(string source) =>
        Assert.Contains("does not convert", Assert.ThrowsAny<EvalException>(() => Eval(Area + source)).Message);

    [Fact]
    public void A_derived_argument_is_refused() => Assert.Contains("takes no derived type", Assert.ThrowsAny<EvalException>(
        () => Eval("(defn f [(s :type System.IO.Stream :filter [:exact :converted])] s) (f (new System.IO.MemoryStream))")).Message);

    [Theory]
    [InlineData("(def (d :type Double) 2.0) (println (area d))")]
    [InlineData("(println (area 1.5) (Box 2.0))")]
    public void Strict_mode_accepts_what_is_let_in(string code) => Assert.Empty(Errors(Area + code));

    [Theory]
    [InlineData("(area 1)", "does not convert")]
    [InlineData("(Box 1)", "does not convert")]
    [InlineData("(def (n :type Integer) 3) (area n)", "which is declared Integer")]
    [InlineData("(defn f [(s :type System.IO.Stream :filter [:exact :converted])] s) (def m (new System.IO.MemoryStream)) (f m)",
        "takes no derived type")]
    public void Strict_mode_reports_what_is_refused(string code, string said) =>
        Assert.Contains(said, Assert.Single(Errors(Area + code)));
}

/// <summary>Where a filter was once wrong.</summary>
public class FilterEdgeTests
{
    [Theory]
    [InlineData("(defrecord B [(w :type Double :filter :converted) n]) (:n (with (B 1 2) :n 3))", "3")]
    [InlineData("(defn f [(s :type System.String :filter :exact)] s) (f \"a\")", "\"a\"")]
    public void What_should_be_let_in_is(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void Strict_mode_reports_a_keyword_given_to_a_strict_enum() => Assert.Single(
        Lispish.LanguageServer.Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp",
            "(defn f [(d :type System.DayOfWeek :strict true)] d)\n(f :monday)"), f => f.Severity == 1);
}
