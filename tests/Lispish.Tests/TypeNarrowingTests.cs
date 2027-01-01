using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of values whose types are worked out through the forms of a program.</summary>
public sealed class TypeNarrowingTests
{
    private const string Shop = """
        (defrecord Order [(id :type Int32) (total :type Decimal) (note :type String) (paid :type Boolean)])
        (defn number [(n :type Number)] n)
        (defn label [(s :type String)] s)
        (defn ship [(o :type Order)] o)
        (defn flag [(b :type Boolean)] b)
        (defn demo [(all :type (List Order)) (one :type (or Order nil)) (deal :type Boolean)]

        """;

    private static List<string> Found(string body, string definitions = "") =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Shop.Replace("(defn demo", definitions + "(defn demo") + body + ")")
            .Where(f => f.Code is "wrong-type" or "unknown-type").Select(f => f.Whole?.Text ?? f.Message)
    ];

    // Each gives a value whose type is worked out, where a String is wanted.
    [Theory]
    [InlineData("(if deal 1 2)", "an Integer")]
    [InlineData("(if deal 1 2M)", "a Number")]
    [InlineData("(if deal 1)", "(or Integer nil)")]
    [InlineData("(if deal 1 (throw (new System.Exception \"no\")))", "an Integer")]
    [InlineData("(when deal 1)", "(or Integer nil)")]
    [InlineData("(unless deal 1)", "(or Integer nil)")]
    [InlineData("(cond deal 1 :else 2)", "an Integer")]
    [InlineData("(cond deal 1)", "(or Integer nil)")]
    [InlineData("(do (label \"a\") 1)", "an Integer")]
    [InlineData("(let [a 1] a)", "an Integer")]
    [InlineData("(try 1 (catch System.Exception e 2) (finally (label \"a\")))", "an Integer")]
    [InlineData("(match deal true 1 :else 2)", "an Integer")]
    [InlineData("(-> all first :total)", "(or Decimal nil)")]
    [InlineData("(->> all (map :total) (reduce + 0))", "a Number")]
    [InlineData("(for [o all :when (:paid o)] (:total o))", "(Seq Decimal)")]
    [InlineData("(if-let [o one] (:total o) 0M)", "a Decimal")]
    [InlineData("(when-let [o one] (:total o))", "(or Decimal nil)")]
    [InlineData("(?? (:total one) 0M)", "a Decimal")]
    public void A_type_goes_through_a_form(string value, string type)
    {
        var said = Assert.Single(Found($"(label {value})"));
        Assert.EndsWith($"which is {type}", said);
    }

    [Theory]
    [InlineData("(if (some? one) (label one) nil)", "which is an Order")]
    [InlineData("(if (nil? one) nil (label one))", "which is an Order")]
    [InlineData("(if (not (nil? one)) (label one) nil)", "which is an Order")]
    [InlineData("(when (some? one) (label one))", "which is an Order")]
    [InlineData("(unless (nil? one) (label one))", "which is an Order")]
    [InlineData("(cond (nil? one) nil :else (label one))", "which is an Order")]
    [InlineData("(and (some? one) (label one))", "which is an Order")]
    [InlineData("(or (nil? one) (label one))", "which is an Order")]
    [InlineData("(let [x (first all)] (if (some? x) (label x) nil))", "which is an Order")]
    [InlineData("(if (matches? Decimal (first (vals {:a 1}))) 1 2) (let [v (first (vals {:a \"b\"}))] (when (matches? Order v) (label v)))", "which matches? has found to be Order")]
    [InlineData("(for [x [one] :when (some? x)] (label x))", "which is an Order")]
    [InlineData("(match (first all) (Order id total note paid) (label total) :else nil)", "which is a Decimal")]
    [InlineData("(match one nil nil o (label o))", "which is an Order")]
    [InlineData("(when (Order? one) (label one))", "which is an Order")]
    [InlineData("(for [[a :as row] [[1 2] [3 4]]] (label (first row)))", "which is (or Integer nil)")]
    public void A_test_narrows_what_it_tests(string body, string ending) =>
        Assert.EndsWith(ending, Assert.Single(Found(body)));

    [Theory]
    [InlineData("(if (some? one) (ship one) nil)")]
    [InlineData("(if (nil? one) (label (str one)) (ship one))")]
    [InlineData("(if (some? one) (let [one \"a\"] (label one)) nil)")]
    [InlineData("(label (if deal \"a\" (first (vals {}))))")]
    [InlineData("(label (cond deal \"a\" :else (load)))")]
    [InlineData("(label (if-let [o one] (:note o) \"\"))")]
    [InlineData("(label (-> all first :note))")]
    [InlineData("(let [x one] (if (nil? x) (do (set! x (first all)) (ship x)) nil))")]
    [InlineData("(for [[a :as row] [[1 2] [3 4]]] (label (first (map str row))))")]
    public void Nothing_is_said_of_what_can_fit(string body) => Assert.Empty(Found(body));

    [Theory]
    [InlineData("(defn total-of [(o :type Order)] (:total o))", "(label (total-of (first all)))", "which is a Decimal")]
    [InlineData("(defn two [] (let [a 1] (inc a)))", "(label (two))", "which is an Integer")]
    [InlineData("(defn total-of [(o :type Order)] (:total o))", "(label (first (map total-of all)))", "which is (or Decimal nil)")]
    public void A_result_that_is_not_declared_is_worked_out(string definitions, string body, string ending) =>
        Assert.EndsWith(ending, Assert.Single(Found(body, definitions)));

    [Fact]
    public void A_function_in_terms_of_itself_ends() =>
        Assert.Empty(Found("(label (again 3))", "(defn again [n] (if (pos? n) (again (dec n)) n))"));

    [Fact]
    public void A_pipeline_is_typed_without_annotations_on_locals()
    {
        var said = Assert.Single(Found("""
            (let [large (for [o all :when (> (:total o) 100M)] (:id o))]
              (map label large))
            """));
        Assert.Contains("Int32", said);
    }

    [Theory]
    [InlineData("(when (:note one) 1)")]
    [InlineData("(let [o (first all)] (when (:total o) 1))")]
    public void A_worked_out_type_is_judged_as_a_condition(string body) => Assert.Single(Found(body));

    [Fact]
    public void A_result_is_worked_out_in_the_file_that_defines_it()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "sizes.lsp"), "(defn size [] (let [a 1] a))");
        var main = Path.Combine(folder, "main.lsp");
        File.WriteAllText(main, "(require \"sizes.lsp\")\n(defn label [(s :type String)] s)\n(label (size))");
        var server = Server.ForCheck(() => new Evaluator());
        server.Reach(main);

        var said = Assert.Single(server.Check(main).Findings, f => f.Code == "wrong-type");

        Assert.EndsWith("which is an Integer", said.Whole?.Text ?? said.Message);
    }
}
