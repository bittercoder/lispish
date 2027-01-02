using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of = between a value of an enum and what is written for one of its members.</summary>
public sealed class EnumComparisonCheckTests
{
    private const string Day =
        "(def d (new System.DayOfWeek))\n(defn given [(x :type System.DayOfWeek)] :returns Boolean ";

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(= d :Sunday)")]
    [InlineData("(= :sunday d)")]
    [InlineData("(not= d :Monday)")]
    [InlineData("(!= d :Monday)")]
    [InlineData("(/= d :Monday :Friday)")]
    [InlineData("(= (.DayOfWeek (new System.DateTime 2020 1 1)) :Wednesday)")]
    public void A_member_of_the_enum_is_compared(string code)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(def d (new System.DayOfWeek))\n" + code);
        Assert.Empty(Found("(def d (new System.DayOfWeek))\n(println " + code + ")"));
    }

    [Theory]
    [InlineData("(= x :Friday)")]
    [InlineData("(/= :Friday x)")]
    public void A_parameter_of_the_enum_is_compared_with_a_member(string code) =>
        Assert.Empty(Found(Day + code + ")"));

    [Theory]
    [InlineData("(println (= d :Sundy))")]
    [InlineData("(println (not= :Sundy d))")]
    [InlineData("(defn g [] :returns System.DayOfWeek d)\n(println (= (g) :Mondy))")]
    [InlineData("(defrecord R [(day :type System.DayOfWeek)])\n(println (= (:day (R :monday)) :Mondy))")]
    [InlineData("(given d)\n(defn other [(y :type System.DayOfWeek)] :returns Boolean (= y :Sundy))")]
    public void A_keyword_that_names_no_member_is_reported_as_the_run_reports_it(string code)
    {
        var finding = Assert.Single(Found(Day + "true)\n" + code));
        Assert.Contains("is not a System.DayOfWeek", finding.Message);
    }

    [Fact]
    public void Text_is_still_another_kind() =>
        Assert.Equal("wrong-type", Assert.Single(Found("(def d (new System.DayOfWeek))\n(println (= d \"Sunday\"))")).Code);

    [Fact]
    public void A_Single_is_called_a_Single()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(defn f [(s :type String)] s)\n(f 2.0f)"));
        Assert.Contains("this is a Single", DiagnosticRenderer.Render(error));
    }
}
