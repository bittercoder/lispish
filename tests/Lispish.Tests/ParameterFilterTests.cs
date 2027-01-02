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

    private const string Picky = "(defn not-whole [given way] (not= given 'Integer)) (defn f [(w :type Double :filter not-whole)] w) "
        + "(defn g [(w :type Number :rejects [Integer Decimal])] w) (defrecord Crate [(size :type Number :rejects Integer)]) ";

    [Theory]
    [InlineData("(f 1.5)", "1.5")]
    [InlineData("(f (cast Single 1.5))", "1.5")]
    [InlineData("(g 1.5)", "1.5")]
    [InlineData("(:size (Crate 1.5))", "1.5")]
    [InlineData("(defn h [(w :type Double :filter (fn [given way] (= way :converted)))] w) (h 1)", "1.0")]
    public void What_a_function_or_rejects_allows_is_taken(string source, string expected) =>
        Assert.Equal(expected, Eval(Picky + source));

    [Theory]
    [InlineData("(f 1)")]
    [InlineData("(g 1)")]
    [InlineData("(g 1M)")]
    [InlineData("(Crate 1)")]
    public void What_a_function_or_rejects_refuses_is_not(string source) =>
        Assert.Contains("does not take", Assert.ThrowsAny<EvalException>(() => Eval(Picky + source)).Message);

    [Theory]
    [InlineData("(def seen (atom 0)) (defn h [(w :type Double :filter (fn [g w] (> @seen 0)))] w)", "has to be pure")]
    [InlineData("(defn h [(w :type Double :filter (fn [g] true))] w)", "take a type and a way")]
    [InlineData("(defn h [(w :type Double :filter (fn [g w] (> (/ 1 0) 0)))] w) (h 1.0)", "The filter of w failed")]
    [InlineData("(defn h [(w :type Integer :rejects System.UInt64)] w)", "refuses nothing")]
    public void A_filter_that_cannot_be_used_says_why(string source, string said) =>
        Assert.Contains(said, Assert.ThrowsAny<EvalException>(() => Eval(source)).Message);

    [Theory]
    [InlineData("(g 1)")]
    [InlineData("(def (n :type Integer) 3) (g n)")]
    public void Strict_mode_reports_a_rejected_type(string code) => Assert.Contains("does not take", Assert.Single(Errors(Picky + code)));

    private const string Wait = "(defn wait [(seconds :type Double :strict true "
        + ":accepts (:type String :converter (fn [s] (System.Double:Parse s))))] seconds) "
        + "(defrecord Named [(size :type Integer :accepts (:type String :converter (fn [s] (count s))))]) ";

    [Theory]
    [InlineData("(wait \"2.5\")", "2.5")]
    [InlineData("(wait 2.5)", "2.5")]
    [InlineData("(:size (Named \"abc\"))", "3")]
    public void What_accepts_lists_is_converted_past_strict(string source, string expected) =>
        Assert.Equal(expected, Eval(Wait + source));

    [Theory]
    [InlineData("(wait 2)", "does not convert")]
    [InlineData("(defn f [(n :type Integer :accepts (:type String :converter (fn [s] s)))] n) (f \"a\")", "must be Integer")]
    [InlineData("(defn f [(n :type Integer :accepts (:type String :converter (fn [s] (/ 1 0))))] n) (f \"a\")",
        "The converter of n failed")]
    [InlineData("(defn f [(n :type Integer :accepts (:type String :converter (fn [s] (println s))))] n)", "has to be pure")]
    [InlineData("(defn f [(n :type Integer :accepts String)] n)", "has no conversion from String")]
    public void A_conversion_that_cannot_be_made_says_why(string source, string said) =>
        Assert.Contains(said, Assert.ThrowsAny<EvalException>(() => Eval(Wait + source)).Message);

    [Theory]
    [InlineData("(println (wait \"1\") (Named \"ab\"))")]
    [InlineData("(def (s :type String) \"1\") (println (wait s))")]
    public void Strict_mode_accepts_what_accepts_lists(string code) => Assert.Empty(Errors(Wait + code));

    [Theory]
    [InlineData("(wait 1)")]
    [InlineData("(wait :a)")]
    public void Strict_mode_still_reports_what_is_not_listed(string code) => Assert.Single(Errors(Wait + code));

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

/// <summary>What an editor says of what a parameter converts from.</summary>
public class ConversionHelpTests
{
    [Theory]
    [InlineData("(w :type Double)", true)]
    [InlineData("(w :type Double :strict true)", false)]
    public void Completion_offers_a_name_that_would_be_converted(string parameter, bool offered)
    {
        var source = $"(def (tot-a :type String) \"\")\n(def (tot-b :type Integer) 3)\n(defn area [{parameter}] w)\n(area tot";
        using var evaluator = new Evaluator();
        var found = new Completer(evaluator).Complete(source, source.Length)!;
        Assert.Equal(offered ? "tot-b" : "tot-a", found.Items[0]);
    }

    [Theory]
    [InlineData("(w :type Double)", "w - Also takes an Integer or a Single, converted")]
    [InlineData("(w :type Integer :accepts (:type String :converter (fn [s] (count s))))", "w - Also takes a String, converted")]
    public void The_doc_says_what_a_parameter_converts_from(string parameter, string said)
    {
        var source = $"(defn f \"Does it.\" [{parameter}] w) (f";
        using var evaluator = new Evaluator();
        var shown = new Completer(evaluator).Documentation("f", source)!;
        Assert.Contains(said, shown);
    }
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

public class RejectsEdgeTests
{
    [Theory]
    [InlineData("(defunion Shape (Circle r) (Square s)) (defn f [(x :type Any :rejects Shape)] x) (f (Circle 1))")]
    [InlineData("(defunion Tree<A> (Leaf (v :type A)) (Node (l :type Any))) (defn f [(x :type Any :rejects Tree)] x) (f (Leaf 1))")]
    [InlineData("(defn f [(x :type Any :rejects System.String)] x) (f \"a\")")]
    public void What_rejects_names_is_refused(string source) =>
        Assert.Contains("does not take", Assert.ThrowsAny<EvalException>(() => Eval(source)).Message);

    [Fact]
    public void A_generic_union_does_not_refuse_what_is_not_one() => Assert.Equal("1", Eval(
        "(defunion Tree<A> (Leaf (v :type A)) (Node (l :type Any))) (defn f [(x :type Any :rejects Tree)] x) (f 1)"));

    // A parameter that takes a container has every argument looked at before any of them is claimed.
    private const string Beside = "(defn f [(a :type (Atom Integer)) (w :type Double :strict true "
        + ":accepts (:type String :converter (fn [s] (System.Double:Parse s))))] w) "
        + "(defrecord Held [(a :type (Atom Integer)) (w :type Double :strict true "
        + ":accepts (:type String :converter (fn [s] (System.Double:Parse s))))]) ";

    [Theory]
    [InlineData("(f (atom 1) \"2.5\")")]
    [InlineData("(:w (Held (atom 1) \"2.5\"))")]
    [InlineData("(:w (with (Held (atom 1) 1.5) :w \"2.5\"))")]
    public void Beside_a_container_accepts_still_converts(string source) => Assert.Equal("2.5", Eval(Beside + source));

    [Theory]
    [InlineData("(f (atom 1) 2)")]
    [InlineData("(Held (atom 1) 2)")]
    [InlineData("(with (Held (atom 1) 1.5) :w 2)")]
    public void Beside_a_container_strict_still_refuses(string source) =>
        Assert.Contains("does not convert", Assert.ThrowsAny<EvalException>(() => Eval(Beside + source)).Message);
}

public class FilterToolingTests
{
    [Fact]
    public void Rejects_does_not_read_a_type_with_items_as_two_types()
    {
        const string Source = "(defn f [(x :type Any :rejects (Vector Integer))] x)";
        const string Said = ":rejects takes a type, or a vector of types, got (Vector Integer)";
        Assert.Contains(Said, Assert.ThrowsAny<EvalException>(() => Interop.Eval(Source)).Message);
        Assert.Contains(Lispish.LanguageServer.Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Source),
            f => f.Detail?.Contains(Said) == true);
    }

    [Theory]
    [InlineData("(defn not-whole [g w] true)\n(defn f [(w :type Double :filter not-whole)] w)\n(f 1.0)")]
    [InlineData("(defn parse-it [s] 1)\n(defn f [(w :type Integer :accepts (:type String :converter parse-it))] w)\n(f 1)")]
    public void A_function_that_only_a_parameter_names_is_used(string code) => Assert.DoesNotContain(
        Lispish.LanguageServer.Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", code),
        f => f.Code == "unused");

    [Fact]
    public void Completion_survives_a_filter_that_is_wrong()
    {
        const string source = "(def (total :type Integer) 3)\n(defn f [(w :type Double :strict yes)] w)\n(f tot";
        using var evaluator = new Evaluator();
        Assert.Contains("total", new Completer(evaluator).Complete(source, source.Length)!.Items);
    }
}
