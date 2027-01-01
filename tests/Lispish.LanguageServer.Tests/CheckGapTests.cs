namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class CheckGapTests
{
    private const string Paint = "(defenum Colour :sea-green :red)\n(defn paint [(c :type Colour)] c)\n";

    private static string[] Codes(string text) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///main.lsp", text).Select(f => f.Code!)];

    [Theory]
    [InlineData("(paint :seagren)")]
    [InlineData("(paint :Blue)")]
    [InlineData("(def (c :type Colour) :Rde)")]
    [InlineData("(defn mix [] :returns Colour :Blue)")]
    public void A_misspelled_enum_keyword_is_reported(string source) =>
        Assert.Contains("wrong-type", Codes(Paint + source));

    // Running takes each of these, whatever the case and hyphens of a member.
    [Theory]
    [InlineData("(paint :seagreen)")]
    [InlineData("(paint :SeaGreen)")]
    [InlineData("(def (c :type Colour) :Red)")]
    [InlineData("(defn mix [] :returns Colour :Red)")]
    public void Any_spelling_of_an_enum_keyword_is_accepted(string source)
    {
        Assert.Empty(Codes(Paint + source));
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Paint + source);
    }

    [Theory]
    [InlineData("(-> :blue paint)")]
    [InlineData("(->> :blue (paint))")]
    [InlineData("(-> :red paint (paint))\n(-> 5 paint)")]
    public void A_step_of_a_threading_macro_is_checked(string source) =>
        Assert.Contains("wrong-type", Codes(Paint + source));

    [Theory]
    [InlineData("(defn f [infer] (infer (paint :blue)))")]
    [InlineData("(defn f [check] (check (paint :blue)))")]
    [InlineData("(let [unknowns (fn [x] x)] (unknowns (paint :blue)))")]
    public void The_arguments_of_a_local_named_as_a_question_are_checked(string source) =>
        Assert.Contains("wrong-type", Codes(Paint + source));

    private const string Testing = "(require lispish.testing :refer (deftest is throws?))\n";

    [Theory]
    [InlineData("(deftest \"refuses\" (is (throws? (paint :blue))))")]
    [InlineData("(deftest \"refuses\" (is (throws? (paint))))")]
    [InlineData("(deftest \"refuses\" (is (throws? (-> :blue paint))))")]
    public void A_call_that_is_expected_to_throw_is_not_reported(string source) =>
        Assert.Empty(Codes(Testing + Paint + source));

    [Fact]
    public void A_misspelled_name_is_still_reported_where_a_throw_is_expected() =>
        Assert.Contains("undefined-symbol", Codes(Testing + "(deftest \"refuses\" (is (throws? (pant 1))))"));

    // The inner -> is given the value of the outer one, so its first step is no value of its own.
    [Fact]
    public void A_threading_macro_that_is_a_step_is_not_judged_by_itself() =>
        Assert.Empty(Codes("(defn f [(c :type String)] c)\n(-> \"a\" (-> f f))"));

    [Fact]
    public void A_method_called_wrongly_where_a_throw_is_expected_is_not_reported() =>
        Assert.DoesNotContain("wrong-arity", Codes(Testing + "(defrecord box [n] (:members (method Area [this] Int32 1)))\n"
                           + "(deftest \"refuses\" (is (throws? (.Area (box 1) 2))))"));

    [Fact]
    public void The_members_of_a_union_are_not_offered_as_fields()
    {
        const string Text = "(defunion shape (circle radius) (:members (method Area [this] Object 1)))\n(:";

        using var evaluator = new Evaluator();
        var offered = new Completer(evaluator).Complete(Text, Text.Length).Items;

        Assert.Contains(":radius", offered);
        Assert.DoesNotContain(":method", offered);
    }

    // Only an empty list is of both, so what never fits there is reported as it is between two lists.
    [Theory]
    [InlineData("(defn f [(m :type (Map Keyword (List Integer)))] m)\n(defn g [(s :type {:a (List String)})] (f s))")]
    [InlineData("(defn f [(s :type {:a (List Integer)})] s)\n(defn g [(m :type (Map Keyword (List String)))] (f m))")]
    public void Items_that_never_fit_are_reported_between_a_shape_and_a_map(string source) =>
        Assert.Contains("wrong-type", Codes(source));
}
