namespace Lispish.Tests;

public sealed class TypeSoundnessTests
{
    private const string Sizes =
        "(defenum Size :small :large)\n(defrecord Drink [(size :type Size)])\n";

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(match (:size (Drink :LARGE)) :large \"L\" _ \"?\")")]
    [InlineData("(match (:size (with (Drink :small) :size :Large)) :large \"L\" _ \"?\")")]
    [InlineData("(def d (Drink :Large))\n(get {:large \"L\"} (:size d))")]
    [InlineData("(def d (Drink :Large))\n({:large \"L\"} (:size d))")]
    [InlineData("(defunion Cup (mug (size :type Size)))\n(match (mug :LARGE) (mug s) (match s :large \"L\" _ \"?\"))")]
    public void A_field_of_an_enum_holds_its_value(string source) => Assert.Equal("\"L\"", Run(Sizes + source));

    [Theory]
    [InlineData("(def n (assoc {:large 1} (:size (Drink :large)) 2))\n(str (count n) (:large n))", "\"12\"")]
    [InlineData("(str (:size (Drink :large)) \" \" [(:size (Drink :small))])", "\":large [:small]\"")]
    [InlineData("(str (count (dissoc {:large 1} (:size (Drink :large)))))", "\"0\"")]
    [InlineData("(str (count (conj #{:large} (:size (Drink :large)))))", "\"1\"")]
    [InlineData("(str (count (disj #{:large} (:size (Drink :large)))))", "\"0\"")]
    [InlineData("(def e (:size (Drink :large)))\n(str (count (distinct [:large e])) (count (distinct [e :large])))", "\"22\"")]
    public void Declaring_the_type_of_a_field_changes_no_dictionary_set_or_json(string source, string expected) =>
        Assert.Equal(expected, Run(Sizes + source));

    [Fact]
    public void A_host_writes_the_field_of_an_enum_as_its_keyword()
    {
        using var evaluator = new Evaluator();
        var drink = evaluator.EvalAll(Sizes + "(Drink :LARGE)");
        Assert.Equal("{\"size\":\"large\"}", System.Text.Json.JsonSerializer.Serialize<object>(drink));
    }
}
