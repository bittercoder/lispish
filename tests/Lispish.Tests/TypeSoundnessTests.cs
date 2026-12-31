using Lispish.LanguageServer;

namespace Lispish.Tests;

public sealed class TypeSoundnessTests
{
    private const string Sizes =
        "(defenum Size :small :large)\n(defrecord Drink [(size :type Size)])\n";

    private const string Names =
        "(defn name [] :returns String \"x\")\n(defn ints [(v :type (Vector Int32))] v)\n"
        + "(defn set-of [(s :type (Set Int32))] s)\n(defn map-of [(m :type (Map Keyword Int32))] m)\n";

    private static List<Diagnostic> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code == "wrong-type").Select(f => f.Whole!)
    ];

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

    [Theory]
    [InlineData("(defn a [] (ints [1 (name)]))")]
    [InlineData("(defn a [] (ints (vector 1 (name))))")]
    [InlineData("(defn a [] (ints [(name)]))")]
    [InlineData("(defn a [] (set-of #{1 (name)}))")]
    [InlineData("(defn a [] (set-of #{1 \"a\"}))")]
    [InlineData("(defn a [] (set-of (set 1 (name))))")]
    [InlineData("(defn a [] (map-of {:a (name)}))")]
    [InlineData("(defn a [] (map-of (hash-map :a (name))))")]
    [InlineData("(defn a [] (map-of (hash-map :a \"x\")))")]
    [InlineData("(defn a [] (map-of {(name) 1}))")]
    [InlineData("(defn a [] (-> (name) (vector) (ints)))")]
    [InlineData("(defn f [(n :type Int32)] n)\n(defn a [] (f [(name)]))")]
    [InlineData("(defunion Shape (circle (r :type Int32)) (dot))\n(defn a [] (circle \"x\"))")]
    [InlineData("(defunion Shape (circle (r :type Int32)) (dot))\n(defn a [] (circle (name)))")]
    [InlineData("(defrecord R [(n :type Int32)])\n(defn a [] (with (R 1) :n (name)))")]
    [InlineData("(defn a [(s :type String)] :returns (Vector Int32) [s])")]
    [InlineData("(defn a [(s :type String)] :returns Int32 [s])")]
    [InlineData("(defn a [(s :type String)] :returns (Set Int32) #{s})")]
    [InlineData("(defn a [(s :type String)] :returns {:a Int32} {:a s})")]
    [InlineData("(defn-async a [(s :type String)] :returns Int32 s)")]
    [InlineData("(defn a<A> [(x :type A) (s :type String)] :returns Int32 s)")]
    [InlineData("(defn a<A> [(x :type (List A))] :returns Int32 x)")]
    public void What_can_never_fit_is_reported_once(string source) => Assert.Single(Found(Names + source));

    [Theory]
    [InlineData("(defn a [] (ints [1 (count [1])]))")]
    [InlineData("(defn a [x] (ints [1 x]))")]
    [InlineData("(defn a [(x :type (or String Int32))] (ints [x]))")]
    [InlineData("(defn a [] (ints (vec (map count [[1]]))))")]
    [InlineData("(defn a [] (set-of (set [1 2])))")]
    [InlineData("(defn a [x] (set-of (set x)))\n(defn b [] (map-of (hash-map)))")]
    [InlineData("(defn vector [& xs] [1])\n(defn a [] (ints (vector (name))))")]
    [InlineData("(defn f [(v :type (Vector Number))] v)\n(defn a [] (f [1 2.5]))")]
    [InlineData("(defenum C :red)\n(defn f [(v :type (Vector C))] v)\n(defn a [(k :type Keyword)] (f [k]))")]
    [InlineData("(defn a [] (map-of (hash-map :a \"x\" :a 1)))")]
    [InlineData("(defn a<A> [(x :type A)] :returns Int32 x)")]
    [InlineData("(defn a [x (s :type String)] :returns Int32 (if x s 1))")]
    [InlineData("(defn-async one [] :returns Int32 1)\n(defn-async a [] :returns Int32 (one))")]
    public void Nothing_is_said_of_what_may_fit(string source) => Assert.Empty(Found(Names + source));
}
