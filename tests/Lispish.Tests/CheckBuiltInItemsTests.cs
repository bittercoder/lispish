using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>
/// What <c>check</c> says of built-ins given to other functions, of decimals compared with floating point numbers, of
/// the properties of a new .NET object and of what a loop leaves of a list.
/// </summary>
public sealed class CheckBuiltInItemsTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (import System.Collections.Generic.Dictionary)
        (defn text [(s :type String)] :returns Integer 1)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(println (reduce + 0 [\"a\"]))")]
    [InlineData("(println (reduce + [\"a\" \"b\"]))")]
    [InlineData("(println (reduce max 0 [\"a\"]))")]
    [InlineData("(println (some inc [\"a\"]))")]
    [InlineData("(println (map inc [\"a\"]))")]
    [InlineData("(println (filter odd? [\"a\"]))")]
    [InlineData("(println (< 1.5M 2.0))")]
    [InlineData("(defn f [(a :type Single) (b :type Decimal)] :returns Boolean (= a b))")]
    [InlineData("(println (/= 1.5M 1 2.0))")]
    [InlineData("(println (max 1.5M 2.0))")]
    [InlineData("(defn f [(a :type Decimal) (b :type Double)] :returns Boolean (>= a b))")]
    [InlineData("(def d (new Dictionary<String,Int32>))\n(println (text (.Keys d)))")]
    [InlineData("(let [d (new Dictionary<String,Int32>)] (println (text (.Count d))))")]
    [InlineData("(let [d (new Dictionary<String,Int32>)] (println (text d.Values)))")]
    [InlineData("(defn f [(xs :type (List Integer))] :returns Integer\n"
                + "  (loop [left xs n 0] (if (empty? left) n (recur (rest left) (+ n (text (first left)))))))")]
    [InlineData("(defn f [(x :type (or System.Uri nil))] :returns Integer (text ?x.Host))")]
    public void What_a_run_refuses_is_reported(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(println (reduce + 0 [1 2]))")]
    [InlineData("(println (reduce + [\"a\"]))")]
    [InlineData("(println (reduce str \"\" [1]))")]
    [InlineData("(println (reduce conj [] [1]))")]
    [InlineData("(println (some string? [1]))")]
    [InlineData("(println (< 1.5M 2))")]
    [InlineData("(println (= 1/2 0.5))")]
    [InlineData("(println (+ 1.5M 2.0))")]
    [InlineData("(println (max 1.5M 1 2.0))")]
    [InlineData("(defn f [(a :type Decimal) (b :type Number)] :returns Boolean (< a b))")]
    [InlineData("(defn f [(ks :type (Seq String))] :returns Integer (count ks))\n"
                + "(println (f (.Keys (new Dictionary<String,Int32>))))")]
    [InlineData("(defn f [(xs :type (List String))] :returns Integer\n"
                + "  (loop [left xs n 0] (if (empty? left) n (recur (rest left) (+ n (count (expect String (first left))))))))")]
    public void What_a_run_takes_is_not_reported(string source) => Assert.Empty(Found(source));
}
