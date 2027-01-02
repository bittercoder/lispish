using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check knows of a call of a name that is declared as a fn type.</summary>
public sealed class HeldFunctionCheckTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn text [(s :type String)] :returns Integer 1)
        (defn whole [(n :type Integer)] :returns Integer n)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] :returns Integer (whole (g 1)))")]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] :returns Integer (g 1))")]
    [InlineData("(defn f [(g :type (or (fn [Integer] Integer) nil))] :returns Integer (if (some? g) (g 1) 0))")]
    [InlineData("(defn f [(g :type (fn [Integer] String)) (x :type Integer)] :returns Integer (text (g x)))")]
    [InlineData("(def (g :type (fn [Integer] Integer)) (comp inc inc))\n(defn f [] :returns Integer (whole (g 1)))")]
    [InlineData("(defn f [(g :type (fn [Integer] String))] :returns Integer (text (first (conj (map g [1]) \"a\"))))\n")]
    [InlineData("(defn f [(g :type (fn [Double] Double))] :returns Double (g 1))")]
    [InlineData("(defn f [(g :type (fn [Double] Double))] :returns Any (map g [1]))")]
    [InlineData("(defn use-it [(f :type (fn [& Integer] Integer))] :returns Integer (f 1))\n(defn g [(h :type (fn [Integer] Integer))] :returns Integer (use-it h))")]
    public void A_call_gives_what_the_type_says(string source) =>
        Assert.DoesNotContain(Found(source), f => f.Code == "strict");

    [Theory]
    [InlineData("(defn f [(g :type (fn [Integer] String))] :returns Integer (whole (g 1)))", "Give n a value that fits")]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] :returns Integer (g \"a\"))", "Give argument 1")]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] :returns Integer (g 1 2))", "Call g with 1 argument")]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] :returns Integer (g))", "Call g with 1 argument")]
    [InlineData("(defn f [(g :type (fn [Integer & Integer] Integer))] :returns Integer (g 1 2 \"a\"))", "Give argument 3")]
    [InlineData("(defn f [(g :type (fn [&key {:n Integer}] Integer))] :returns Integer (g :n \"a\"))", "Give :n")]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] :returns Integer (-> \"a\" g))", "Give argument 1")]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] :returns Integer (count (map g [\"a\"])))", "Give map items of Integer")]
    [InlineData("(defn f [(g :type (fn [Double] Double))] :returns Double (g 9007199254740993))", "write (double 9007199254740993)")]
    [InlineData("(defn f [(g :type (fn [Integer Integer] Integer))] :returns Integer (count (map g [1])))", "Give map a function that takes 1 argument")]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] :returns Integer (reduce g 0 [1]))", "Give reduce a function that takes 2 arguments")]
    public void A_wrong_call_is_reported(string source, string said)
    {
        var found = Assert.Single(Found(source));
        Assert.Contains(said, found.Hint);
    }

    // The run converts what a held function takes and gives, so a function given for one is not refused for that.
    [Theory]
    [InlineData("(defn run [(g :type (fn [Integer] Double))] :returns Double (g 1))\n(run (fn [x] x))")]
    [InlineData("(defn run [(g :type (fn [Integer] Double))] :returns Double (g 1))\n(run whole)")]
    [InlineData("(defn run [(g :type (fn [Integer] Double))] :returns Double (g 1))\n(run (fn [x] :returns Integer 1))")]
    [InlineData("(defn run [(g :type (fn [Integer] Any))] :returns Any (g 1))\n(run (fn [(s :type Double)] s))")]
    public void A_function_whose_result_converts_is_taken(string source) =>
        Assert.DoesNotContain(Found(source), f => f.Severity == 1);

    [Fact]
    public void What_is_threaded_in_is_not_offered_as_written()
    {
        var found = Assert.Single(Found("(defn f [(g :type (fn [Integer] Integer)) (x :type List)] :returns Integer (-> x first g))"));
        Assert.DoesNotContain("(expect Integer (first))", found.Hint);
    }

    [Theory]
    [InlineData("(defn f [(gs :type (List (fn [Integer] Integer)))] :returns Integer (let [g (first gs)] (if (some? g) (g 1) 0)))")]
    [InlineData("(defn f [(g :type (or (fn [Integer] Integer) Keyword))] :returns Integer (g 1))")]
    [InlineData("(defn f<T> [(g :type (fn [T] T)) (x :type T)] :returns Integer (g x))")]
    public void What_the_run_does_not_hold_to_one_type_stays_unknown(string source) =>
        Assert.Contains(Found(source), f => f.Code == "strict");
}
