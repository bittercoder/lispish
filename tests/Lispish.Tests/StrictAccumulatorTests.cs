using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What is known of reify, of accumulators that start empty and of records of one name in two modules.</summary>
// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
[LooseByDefault]
public sealed class StrictAccumulatorTests
{
    private const string Strict = "(language :types :strict)\n";

    private static List<string> Found(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Strict + code)
            .Where(f => f.Severity <= 2).Select(f => f.Whole?.Text ?? f.Message)
    ];

    private const string Shows = "(definterface IShow (Show [this] String))\n";
    private const string Made = "(reify (:implements IShow (Show [this] \"a\")))";

    [Fact]
    public void A_reify_is_a_value_of_its_interface() =>
        Assert.Empty(Found($"{Shows}(defn show [(x :type IShow)] :returns String (.Show x))\n(show {Made})"));

    [Theory]
    [InlineData("(defprotocol P (peek-at [x]))\n(extend IShow P (peek-at [x] 1))", "P")]
    [InlineData("", "System.IDisposable")]
    public void A_reify_is_not_reported_where_it_may_be_taken(string declared, string type) =>
        Assert.DoesNotContain(Found($"{Shows}{declared}\n(defn n [(x :type {type})] :returns Integer 1)\n(n {Made})"),
            said => said.Contains("IShow"));

    [Fact]
    public void A_reify_is_not_your_record() =>
        Assert.Contains("which is an IShow", Assert.Single(Found(
            $"{Shows}(defrecord R [(a :type Integer)])\n(defn n [(x :type R)] :returns Any x)\n(n {Made})")));

    [Fact]
    public void Nothing_is_not_named_where_an_accumulator_changes_its_kind() =>
        Assert.DoesNotContain(Found("(defn want [(s :type String)] :returns String s)\n"
            + "(defn f [] :returns String (loop [n 0 acc []] (if (> n 3) (want acc) (recur (inc n) (concat acc [n])))))"),
            said => said.Contains("Nothing"));

    [Theory]
    [InlineData("Integer")]
    [InlineData("String")]
    [InlineData("(List Integer)")]
    public void A_reify_is_reported_where_a_value_of_the_language_is_wanted(string type) =>
        Assert.Contains("which is an IShow",
            Assert.Single(Found($"{Shows}(defn n [(x :type {type})] :returns Any x)\n(n {Made})")));

    [Theory]
    [InlineData("(loop [n 0 acc []] (if (> n 3) (want (first acc)) (recur (inc n) (conj acc n))))")]
    [InlineData("(loop [n 0 acc {}] (if (> n 3) (want (get acc 1)) (recur (inc n) (assoc acc n n))))")]
    [InlineData("(want (first (reduce (fn [acc x] (conj acc x)) [] [1 2])))")]
    [InlineData("(want (get (reduce (fn [acc x] (assoc acc x x)) {} [1 2]) 1))")]
    public void What_is_put_in_an_empty_accumulator_is_reported_where_it_does_not_fit(string body)
    {
        var wanted = "(defn want [(s :type String)] :returns String s)\n";
        Assert.Contains("Integer", Assert.Single(Found($"{wanted}(defn f [] :returns String {body})")));
    }

    [Theory]
    [InlineData("(loop [n 0 acc []] (if (> n 3) (count acc) (recur (inc n) (conj acc n))))")]
    [InlineData("(loop [n 0 acc []] (if (> n 3) (count acc) (recur (inc n) acc)))")]
    [InlineData("(count (reduce (fn [acc x] (conj acc x)) [] [1 2]))")]
    [InlineData("(count (reduce (fn [acc x] acc) {} [1 2]))")]
    public void An_accumulator_that_is_used_as_it_is_has_no_finding(string body) =>
        Assert.Empty(Found($"(defn f [] :returns Integer {body})"));

    [Theory]
    [InlineData("(defn f [] :returns Integer (want (g/origin)))")]
    [InlineData("(defn f [(q :type g/Point)] :returns Integer (want q))")]
    public void A_modules_record_is_not_your_record_of_the_same_name(string code)
    {
        using var folder = new ScriptFolder();
        folder.Write("geo.lsp", """
            (module geo (export Point origin))
            (defrecord Point [(x :type Integer)])
            (defn origin [] :returns Point (Point 0))
            """);
        var main = folder.Write("main.lsp", Strict + """
            (require "geo.lsp" :as g)
            (defrecord Point [(x :type Integer)])
            (defn want [(p :type Point)] :returns Integer (:x p))

            """ + code);

        var (output, errors) = (new StringWriter(), new StringWriter());
        Assert.Equal(1, Check.Run(main, output, errors));

        Assert.Contains("which is declared geo/Point", errors.ToString());
    }
}
