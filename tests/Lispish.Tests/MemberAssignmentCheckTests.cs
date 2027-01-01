using Lispish.LanguageServer;

namespace Lispish.Tests;

[LooseByDefault]
public class MemberAssignmentCheckTests
{
    private static List<string> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is "wrong-type").Select(f => f.Whole!.Text ?? f.Message)
    ];

    private const string Strict = "(language :types :strict)\n";

    [Theory]
    [InlineData("(defclass C (method Take [this (n int)] int (set! n \"x\") n))")]
    [InlineData("(defclass C (static Take [(n int)] int (set! n \"x\") n))")]
    [InlineData("(defprotocol P (take [this (n :type Integer)])) (defrecord R []) (extend R P (take [this m] (set! m \"x\") m))")]
    [InlineData("(defn twice [(f :type (fn [Int32] Int32))] (f (f 1)))\n(twice (fn [(s :type String)] (.ToUpper s)))")]
    [InlineData("(map (fn [(s :type String)] s) (list 1 2))")]
    [InlineData("(defclass C (method Take [this (n int)] int (set! n nil) n))")]
    public void The_wrong_type_is_reported(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defclass C (method Take [this (s string)] string (set! s nil) s))")]
    [InlineData("(defn twice [(f :type (fn [Int32] Int32))] (f (f 1)))\n(twice (fn [(n :type Integer)] n))")]
    [InlineData("(defn f [] (let [n 1] (set! n \"x\") n))")]
    public void What_may_run_is_not_reported(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [] :returns Object (let [n 1] (set! n \"x\") n))")]
    [InlineData("(defn f [] :returns Object (loop [i 0] (if (< i 1) (do (set! i \"x\") i) i)))")]
    public void Strict_mode_reports_a_name_that_changes_type(string source) => Assert.Single(Found(Strict + source));

    [Theory]
    [InlineData("(defn f [] :returns Object (let [a nil] (set! a 5) a))")]
    [InlineData("(defn f [] :returns Object (let [b 1] (set! b (+ b 1)) b))")]
    [InlineData("(defn f [] :returns Object (let [c \"s\"] (set! c nil) c))")]
    [InlineData("(defn f [] :returns Object (let [s {:found nil}] (set! s {:found 3}) s))")]
    [InlineData("(defn f [] :returns Object (let [s (list nil)] (set! s (list 1)) s))")]
    public void Strict_mode_allows_a_name_that_keeps_its_type_or_holds_nil(string source) =>
        Assert.Empty(Found(Strict + source));

    private const string Words = "(defn word [] :returns String \"w\")\n";

    [Theory]
    [InlineData("(defn f<A> [(x :type A)] :returns A (word))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (str x))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (if true \"w\" x))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (do (println 1) \"w\"))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (let [y \"w\"] y))")]
    public void A_value_that_is_not_of_the_type_variable_is_reported(string source) => Assert.Single(Found(Words + source));

    [Theory]
    [InlineData("(defn f<A> [(x :type A)] :returns A (let [y x] y))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (if (string? x) \"w\" x))")]
    [InlineData("(defn f<A> [(x :type A) (g :type (fn [A] A))] :returns A (g x))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (do (println 1) (identity x)))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (if true x (raise-error \"no\")))")]
    [InlineData("(defn f<A> [(x :type A) y] :returns A (let [x y] x))")]
    [InlineData("(defn f<A> [(xs :type (List A))] :returns A (first xs))")]
    [InlineData("(defn f<A> [(x :type A)] :returns A (if true x (f x)))")]
    [InlineData("(defn f<A> [(xs :type (List A))] :returns A (let [best \"\"] (doseq [x xs] (set! best x)) best))")]
    public void What_may_be_of_the_type_variable_is_not_reported(string source) => Assert.Empty(Found(Words + source));
}
