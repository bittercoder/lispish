using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>The types of loops, patterns, rest parameters, atoms and other everyday forms, which nothing declares.</summary>
public sealed class EverydayInferenceTests
{
    private const string Needs = "(language :types :strict)\n(defn need [(x :type Integer)] :returns Integer x)\n"
        + "(defn text [(x :type String)] :returns String x)\n";

    private static List<Finding> Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Needs + source).Where(f => f.Severity == 1)];

    [Theory]
    [InlineData("(defn f [(n :type Integer)] :returns Integer (loop [i n acc 1] (if (zero? i) acc (recur (dec i) (* acc i)))))")]
    [InlineData("(defn f [(xs :type (List Integer))] :returns Integer (let [[a & more] xs] (need (?? a 0))))")]
    [InlineData("(defn f [(m :type {:a Integer})] :returns Integer (let [{:keys [a]} m] (need a)))")]
    [InlineData("(defn f [(m :type {:a Integer})] :returns Integer (let [{n :a :as all} m] (need n)))")]
    [InlineData("(defn f [(m :type (Map Keyword Integer))] :returns Integer (let [{:keys [a] :or {a 0}} m] (need a)))")]
    [InlineData("(defn f [& (xs :type Integer)] :returns Integer (reduce + 0 xs))")]
    [InlineData("(defn f [(xs :type (Vector Integer)) (i :type Integer)] :returns Integer (need (?? (nth xs i) 0)))")]
    [InlineData("(defn f [(xs :type (Vector Integer))] :returns Integer (need (nth 0 xs 1)))")]
    [InlineData("(def cell (atom 0))\n(swap! cell inc)\n(reset! cell 2)\n(defn f [] :returns Integer (need (deref cell)))")]
    [InlineData("(defn f [] :returns Integer (let [c (atom 0)] (swap! c + 1) (need @c)))")]
    [InlineData("(defn f [(s :type String)] :returns Integer (need (System.Int32:Parse s)))")]
    [InlineData("(defn f [(xs :type (List Integer))] :returns Integer (need (apply + xs)))")]
    public void Everyday_code_is_not_unknown(string source) => Assert.Empty(Errors(source));

    [Theory]
    [InlineData("(text (loop [i 0] (if (< i 3) (recur (inc i)) i)))")]
    [InlineData("(let [[a] [1 2]] (text a))")]
    [InlineData("(let [{:keys [a]} {:a 1}] (text a))")]
    [InlineData("(defn f [& (xs :type Integer)] :returns String (text (first xs)))")]
    [InlineData("(text (nth [1 2] 0))")]
    [InlineData("(def cell (atom 0))\n(text (deref cell))")]
    [InlineData("(text (System.Int32:Parse \"1\"))")]
    [InlineData("(text (apply + [1 2]))")]
    [InlineData("(def n (atom 0))\n(reset! n (+ @n 1))\n(text @n)")]
    [InlineData("(defn f [(m :type (Map Keyword Integer))] :returns String (let [{:keys [a] :or {a 0}} m] (text a)))")]
    public void What_is_worked_out_is_checked(string source) => Assert.Equal("wrong-type", Assert.Single(Errors(source)).Code);

    [Theory]
    // What goes round again is of another type.
    [InlineData("(text (loop [x 1] (if (string? x) x (recur \"a\"))))")]
    [InlineData("(defn f [g] :returns Any (text (loop [x 1] (if (string? x) x (recur (g))))))")]
    // A macro may go round again with anything.
    [InlineData("(defmacro again [] `(recur \"a\"))\n(text (loop [x 1] (if (string? x) x (again))))")]
    // An atom that is written to with another type, or that is given away.
    [InlineData("(def cell (atom 0))\n(reset! cell \"a\")\n(text (deref cell))")]
    [InlineData("(def cell (atom nil))\n(defn fill [c] :returns Any (reset! c \"a\"))\n(fill cell)\n(text (deref cell))")]
    [InlineData("(def cell (atom 0))\n(swap! cell str)\n(text (deref cell))")]
    // The inner loop starts from what the outer one has, which widens.
    [InlineData("(defn f [c d] :returns Any (loop [x 0] (if c (recur (loop [y x] (if d (text y) y))) (if d (recur \"a\") x))))")]
    [InlineData("(def hook (atom nil))\n(text @hook)")]
    // Integer.TryParse gives what it parsed beside whether it did.
    [InlineData("(text (System.Int32:TryParse \"1\" nil))")]
    [InlineData("(defn f [(p :type (Tuple Integer String))] :returns Any (text (nth p -1)))")]
    public void What_may_be_something_else_is_not_said_to_be_wrong(string source) =>
        Assert.DoesNotContain(Errors(source), f => f.Code == "wrong-type");

    [Fact]
    public void A_union_given_where_one_of_its_cases_is_wanted_is_named()
    {
        var found = Assert.Single(Errors(
            "(defunion shape (circle r) (sq s))\n(defn only [(c :type circle)] :returns Integer 1)\n"
            + "(defn f [(s :type shape)] :returns Integer (only s))"));
        Assert.Equal("only: c takes a circle, and s is a shape, which may not be a circle", found.Whole!.Text);
    }
}
