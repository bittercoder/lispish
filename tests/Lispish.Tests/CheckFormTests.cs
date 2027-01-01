namespace Lispish.Tests;

/// <summary>(check form) and (infer expression), which answer without running what they are given.</summary>
public sealed class CheckFormTests
{
    private const string Session = """
        (defenum Colour :red :green)
        (defn paint [(colour :type Colour) &key (coats 1 :type Integer)] (throw "ran"))
        (def total 3)

        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Session);
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Fact]
    public void Check_gives_what_check_would_report_of_a_form()
    {
        Assert.Equal("\"Unknown value\"", Eval("(:title (first (check (paint :gren))))"));
        Assert.Equal("\"colour cannot be :gren\"", Eval("(:message (first (check (paint :gren))))"));
        Assert.Equal(":green", Eval("(:meant (first (check (paint :gren))))"));
    }

    [Theory]
    [InlineData("(check (when true (paint :gren)))")]
    [InlineData("(check (-> :gren paint))")]
    [InlineData("(check (match 1 1 (paint :gren)))")]
    public void Check_looks_inside_the_macros_of_the_language(string form) =>
        Assert.Equal("\"Unknown value\"", Eval($"(:title (first {form}))"));

    [Theory]
    [InlineData("(= c k)")]
    [InlineData("(!= k c)")]
    [InlineData("(/= :green k c)")]
    public void A_wrong_keyword_in_a_comparison_is_shown_where_it_is_compared(string comparison)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Session);
        evaluator.EvalAll("(defn hue [(h :type Colour)] h)\n(def c (hue :red))");

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll($"(def k :blue)\n{comparison}"));

        Assert.Contains("Colour is one of", error.Detail);
        Assert.Equal(2, error.Position.Line);
    }

    [Theory]
    [InlineData("(check (paint :red :coat 2))", "Unknown keyword")]
    [InlineData("(check (paint))", "Wrong number of arguments")]
    [InlineData("(check (paint total))", "Wrong type")]
    [InlineData("(check (paint :red :coats \"two\"))", "Wrong type")]
    [InlineData("(check (fn [paint] (paint :gren)))", "")]
    [InlineData("(do (defmacro with-name [n body] `(let [~n 1] ~body)) (check (with-name y (+ y 1))))", "")]
    [InlineData("(check (mystery 1))", "'mystery' is not defined")]
    public void Check_finds_what_the_session_defines(string source, string title)
    {
        var found = Eval(source);
        if (title.Length == 0) Assert.Equal("()", found);
        else Assert.Contains($":title \"{title}\"", found);
    }

    [Theory]
    [InlineData("(infer 1)", "{:type Integer :knowledge :known}")]
    [InlineData("(infer \"a\")", "{:type String :knowledge :known}")]
    [InlineData("(infer [1 2])", "{:type Vector :knowledge :known}")]
    [InlineData("(infer total)", "{:type Integer :knowledge :known}")]
    [InlineData("(infer (paint :red))", "{:type Any :knowledge :unknown :because \"paint does not say what it returns\"}")]
    [InlineData("(infer nothing-here)", "{:type Any :knowledge :unknown :because \"nothing-here is not defined\"}")]
    [InlineData("(infer (.Length \"abc\"))", "{:type Any :knowledge :unknown :because \"what a .NET member gives is not known\"}")]
    [InlineData("(infer (System.Math:Abs -1))", "{:type Any :knowledge :unknown :because \"what a .NET member gives is not known\"}")]
    public void Infer_says_what_type_an_expression_would_give(string source, string expected) =>
        Assert.Equal("true", Eval($"(= {source} {expected.Replace("Integer", "(quote Integer)").Replace("String", "(quote String)").Replace("Vector", "(quote Vector)").Replace("Any", "(quote Any)")})"));

    [Theory]
    [InlineData("(infer (if (pos? total) 1 2))", "Integer")]
    [InlineData("(infer (let [a \"a\"] a))", "String")]
    [InlineData("(do (defn one [] 1) (infer (one)))", "Integer")]
    [InlineData("(do (defn twice [(n :type Int32)] (if (pos? n) n n)) (defn both [] (let [a (twice 1)] a)) (infer (both)))", "Int32")]
    [InlineData("(do (def s \"a\") (infer (identity s)))", "String")]
    public void Infer_works_through_the_forms_of_an_expression(string source, string type) =>
        Assert.Equal(type, Eval($"(:type {source})"));

    [Theory]
    [InlineData("(defn pick [(f :type Boolean)] (if f 1 2))", "Write :returns Integer after its parameters.")]
    [InlineData("(defn pick [] (let [a \"a\"] a))", "Write :returns String after its parameters.")]
    [InlineData("(defn pick [&optional (n 1)] n)", "Write (n 1 :type Integer).")]
    public void Unknowns_offers_what_is_worked_out_of_a_body(string source, string fix) =>
        Assert.Equal($"\"{fix}\"", Eval($"{source} (:fix (first (filter (fn [u] (= (:in u) 'pick)) (unknowns))))"));
}
