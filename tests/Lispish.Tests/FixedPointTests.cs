using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>Results that strict mode works out of recursion and of forms that have no signature.</summary>
public sealed class FixedPointTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn need [(s :type String)] :returns String s)
        (defn len [(xs :type (List Integer))] (if (empty? xs) 0 (+ 1 (len (rest xs)))))
        (defn fact [(n :type Integer)] (if (= n 0) 1 (* n (fact (- n 1)))))
        (defn ev? [(n :type Integer)] (if (= n 0) true (not (od? (- n 1)))))
        (defn od? [(n :type Integer)] (try (ev? n) (catch System.Exception e false)))
        (defn fib [(n :type Integer)] (match n 0 0 m (dosync (+ m (pong (- m 1))))))
        (defn pong [(n :type Integer)] (check-on-error n (number? n) "a number" (if (= n 0) 0 (fib (- n 1)))))
        (defn last-of<T> [(x :type T) (n :type Integer)] (if (= n 0) x (first [(last-of x (- n 1))])))
        (defn-async down [(n :type Integer)] (if (= n 0) 0 (await (down (- n 1)))))
        (defn-async sum [(n :type Integer)] (if (= n 0) 0 (+ n (await (sum (- n 1))))))

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(let [x (g (- n 1))] (+ x 1))")]
    [InlineData("(let [x (g (- n 1))] x)")]
    public void A_name_bound_to_a_recursive_result_has_its_type(string other)
    {
        var function = $"(defn g [(n :type Integer)] (if (= n 0) 0 {other}))\n";
        Assert.Equal("wrong-type", Assert.Single(Found(function + "(defn f [] :returns String (need (g 3)))")).Code);
        Assert.Equal("wrong-type", Assert.Single(Found("(defn f [] :returns String (need (g 3)))\n" + function)).Code);
    }

    [Fact]
    public void Recursion_needs_no_returns() => Assert.Empty(Found(""));

    [Theory]
    [InlineData("(defn f [] :returns String (need (len (list 1))))")]
    [InlineData("(defn f [] :returns String (need (fact 3)))")]
    [InlineData("(defn f [] :returns String (need (ev? 3)))")]
    [InlineData("(defn f [] :returns String (need (od? 3)))")]
    [InlineData("(defn f [] :returns String (need (fib 3)))")]
    [InlineData("(defn f [] :returns String (need (pong 3)))")]
    [InlineData("(defn-async f [] :returns String (need (await (down 3))))")]
    [InlineData("(defn-async f [] :returns String (need (await (sum 3))))")]
    public void A_recursive_result_of_the_wrong_type_is_reported(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [x] x)", "as nothing says what x holds")]
    [InlineData("(defn-async f [(n :type Integer)] (if (= n 0) 0 (f (- n 1))))", "as f is async, so this call gives a task")]
    [InlineData("(defn f [x] (let [y x] (need y)))", "as nothing says what x holds")]
    [InlineData("(defn any [] :returns Any 1)\n(defn f [] (need (if true (any) \"a\")))", "as any returns Any")]
    [InlineData("(defn f [(g :type (fn [Integer] Integer))] (let [h g] (h 1)))", "as what h gives is only known when it runs")]
    [InlineData("(defn f [xs] (need (first xs)))", "as nothing says what xs holds")]
    [InlineData("(defn f [x] (try x (catch System.Exception e 0)))", "as nothing says what x holds")]
    public void An_unknown_type_has_a_reason(string source, string reason) =>
        Assert.Contains(Found(source), f => f.Whole?.Text?.Contains(reason) == true);

    [Theory]
    [InlineData("(defn f [] :returns String (need (fstr \"a\")))")]
    [InlineData("(defn f [] (using [z (new System.IO.MemoryStream)] 1))")]
    [InlineData("(defn f [(m :type (Map Keyword Integer))] :returns Integer (?? (:a m) 0))")]
    [InlineData("(defn f [] (fn [(x :type Integer)] :returns String \"a\"))")]
    public void A_listed_form_has_a_type(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [] :returns Integer (need (fstr \"a\")))")]
    [InlineData("(defn f [] :returns String (need (using [z (new System.IO.MemoryStream)] 1)))")]
    [InlineData("(defn f [(m :type (Map Keyword Integer))] :returns String (need (:a m)))")]
    [InlineData("(defn f [(g :type (fn [String] String))] :returns String (g \"a\"))\n(defn h [] (need (fn [x] x)))")]
    public void A_listed_form_of_the_wrong_type_is_reported(string source) =>
        Assert.Contains(Found(source), f => f.Code is "wrong-type" or "may-be-nil");
}
