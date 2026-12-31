namespace Lispish.Tests;

public class ValueSetTests
{
    private const string Theme = "(defn f [(theme :type (one-of :light :dark))] theme) ";

    private const string Strategy =
        "(defenum Strategy \"What to do.\" (:one-for-one \"restarts it\") :one-for-all) (defn f [(s :type Strategy)] s) ";

    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData(Theme + "(f :dark)", ":dark")]
    [InlineData("(defn f [(s :type (suggest :csv :tsv))] s) (f \"text/csv\")", "\"text/csv\"")]
    [InlineData("(defn f [(n :type (one-of (1 \"one\") \"two\" true nil))] n) (list (f 1) (f \"two\") (f nil))", "(1 \"two\" nil)")]
    [InlineData("(defn f [&key (theme :light :type (one-of :light :dark))] theme) (list (f) (f :theme :dark))", "(:light :dark)")]
    public void A_value_of_a_set_is_taken(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn f [(x :type (one-of (:a \"the a\") :b))] x)", "(f x)")]
    public void The_signature_keeps_the_name_of_a_parameter_with_a_set(string code, string expected)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(code);

        Assert.Equal(expected, evaluator.SignaturesOf("f")[0].ToString());
    }

    private const string Colour =
        "(defenum Colour :DarkRed :green :one-for-one) (defn p [(c :type Colour)] c) ";

    [Theory]
    [InlineData(":DarkRed")]
    [InlineData(":darkred")]
    [InlineData(":dark-red")]
    [InlineData(":Dark-Red")]
    public void A_value_of_an_enum_is_taken_however_it_is_spelled(string written)
    {
        Assert.Equal(":DarkRed", Run($"{Colour}(p {written})"));
        Assert.Equal(":DarkRed", Run($"{Colour}(defn e [] :returns Colour {written}) (e)"));
        Assert.Equal(":DarkRed", Run($"{Colour}(def (d :type Colour) {written}) d"));
        Assert.Equal(":DarkRed", Run($"{Colour}(cast Colour {written})"));
        Assert.Equal(":DarkRed", Run($"{Colour}(expect Colour {written})"));
        Assert.Equal("true", Run($"{Colour}(= (p :DarkRed) {written})"));
        Assert.Equal("1", Run($"{Colour}(case (p :DarkRed) {written} 1 :green 2)"));
        Assert.Equal("1", Run($"{Colour}(match (p :DarkRed) {written} 1 _ 2)"));
    }

    [Theory]
    [InlineData("(defn d [(x :type System.DayOfWeek)] x) (d :monday)", ":Monday")]
    [InlineData("System.AttributeTargets:Class [(cast System.IO.FileShare #{:read :Write})]", "[:ReadWrite]")]
    [InlineData("(values-of System.EnvironmentVariableTarget)", "([:Process nil] [:User nil] [:Machine nil])")]
    [InlineData("[(cast System.Environment+SpecialFolder :my-documents)]", "[:MyDocuments]")]
    [InlineData(Colour + "(values-of Colour)", "([:DarkRed nil] [:green nil] [:one-for-one nil])")]
    [InlineData(Colour + "[(p :OneForOne) Colour:DarkRed]", "[:one-for-one :DarkRed]")]
    public void A_dotnet_value_is_shown_as_dotnet_names_it_and_a_defenum_value_as_written(string code, string expected) =>
        Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData(Colour + "(defn f [(x :type Colour)] :returns (match-arg x :DarkRed Integer :green String :one-for-one Integer) "
        + "(if (= x :green) \"g\" 1)) (f :dark-red)", "1")]
    [InlineData("(defn f [(k :type Keyword)] :returns (match-arg k :readonly Integer :other String) (if (= k :readonly) 1 \"x\")) (f :read-only)",
        "\"x\"")]
    public void A_case_of_match_arg_is_picked_by_spelling_only_for_an_enum(string code, string expected) =>
        Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(one-of :a-b-c-d)", ":abcd", ":a-b-c-d")]
    [InlineData("System.DayOfWeek", ":mondy", ":Monday")]
    [InlineData("System.IO.FileShare", ":read-writ", ":ReadWrite")]
    public void A_near_value_is_suggested_whatever_its_case_and_hyphens(string type, string written, string meant)
    {
        var error = Assert.Throws<EvalException>(() => Run($"(defn f [(x :type {type})] x) (f {written})"));
        Assert.Contains($"Did you mean {meant}?", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void A_rule_that_asks_for_a_value_of_an_enum_holds_however_it_is_spelled() =>
        Assert.Equal("f: :y is required when x is :dark-red", Fails(Colour
            + "(defn f [(x :type Colour) &key y] (declare (require y :when x :dark-red)) x) (f :darkred)"));

    [Theory]
    [InlineData(Theme + "(f :drak)", "f: theme must be one of :light or :dark, but was given :drak")]
    [InlineData("(defn f [&key (theme nil :type (one-of :light :dark))] theme) (f :theme 3)",
        "f: theme must be one of :light or :dark, but was given 3")]
    [InlineData(Strategy + "(f :one-for-al)", "f: s must be one of :one-for-one or :one-for-all, but was given :one-for-al")]
    [InlineData(Strategy + "(= (f :one-for-all) :one-for-al)", "=: Strategy is one of :one-for-one or :one-for-all, not :one-for-al")]
    [InlineData("(defn f [(x :type (one-of))] x)", "(one-of) is not a type")]
    [InlineData("(defn f [(x :type (one-of abc))] x)", "(one-of abc) is not a type")]
    [InlineData("(defenum E)", "defenum expects (defenum Name \"doc\" value...)")]
    [InlineData("(defenum E \"a\")", "defenum expects (defenum Name \"doc\" value...)")]
    [InlineData("(defenum E a)", "defenum: a value is a keyword, or (keyword \"description\"), got a")]
    [InlineData("(defenum E :a-b :aB)", "defenum: :aB is the same member of E as :a-b")]
    [InlineData("(defenum E :DarkRed :darkred)", "defenum: :darkred is the same member of E as :DarkRed")]
    [InlineData("(defenum E :1)", "defenum: :1 does not make a valid C# name")]
    public void A_value_outside_a_set_fails(string code, string message) => Assert.Equal(message, Fails(code));

    [Theory]
    [InlineData(Strategy + "(f :one-for-all)", ":one-for-all")]
    [InlineData(Strategy + "(type-of (f :one-for-all))", "Strategy")]
    [InlineData(Strategy + "(= (f :one-for-all) :one-for-all Strategy:OneForAll)", "true")]
    [InlineData(Strategy + "(= :one-for-one (f :one-for-all))", "false")]
    [InlineData(Strategy + "(case (f :one-for-all) :one-for-one 1 :one-for-all 2)", "2")]
    [InlineData(Strategy + "(case (f :one-for-all) (:one-for-one :one-for-all) 1)", "1")]
    [InlineData(Strategy + "(match (f :one-for-all) :one-for-one 1 :one-for-all 2)", "2")]
    [InlineData("(case System.DayOfWeek:Monday :monday 1 2)", "1")]
    [InlineData("(match System.DayOfWeek:Monday :monday 1 _ 2)", "1")]
    [InlineData("(def (d :type System.DayOfWeek) :monday) (list d (type-of d))", "(:Monday System.DayOfWeek)")]
    [InlineData("(defn f [&key (d :friday :type System.DayOfWeek)] (type-of d)) (list (f) (f :d :monday))",
        "(System.DayOfWeek System.DayOfWeek)")]
    [InlineData("(defn f [& (d :type System.DayOfWeek)] d) (f :monday :friday)", "(:Monday :Friday)")]
    [InlineData("(defn f [(a :type System.IO.FileAccess)] a) (f #{:read :write})", ":ReadWrite")]
    [InlineData("(defn f [(a :type System.AttributeTargets)] a) (f #{:class :enum})", "#{:Class :Enum}")]
    [InlineData("(= System.AttributeTargets:Class #{:class})", "true")]
    public void An_enum_is_written_as_keywords(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData(Strategy + "(values-of Strategy)", "([:one-for-one \"restarts it\"] [:one-for-all nil])")]
    [InlineData("(values-of (one-of :a (:b \"the b\")))", "([:a nil] [:b \"the b\"])")]
    [InlineData("(count (values-of System.DayOfWeek))", "7")]
    public void Values_of_lists_a_set(string code, string expected) => Assert.Equal(expected, Run(code));

    [Fact]
    public void Values_of_a_type_with_no_set_fails() => Assert.Equal("values-of: String has no set of values", Fails("(values-of String)"));
}
