using Lispish;

namespace Lispish.Tests;

public class SequenceFunctionTests
{
    private const string From = "(defn numbers-from [n] (lazy-seq (cons n (numbers-from (+ n 1)))))";

    private static string Eval(string source, int maxDepth = 100)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(From + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(count (rest [1 2]))", "1")]
    [InlineData("(count (rest (rest [1 2 3])))", "1")]
    [InlineData("(count (rest []))", "0")]
    [InlineData("(System.String:Join \",\" (rest [1 2 3]))", "\"2,3\"")]
    [InlineData("(take 5 (numbers-from 0))", "(0 1 2 3 4)")]
    [InlineData("(take 2 '(1 2 3))", "(1 2)")]
    [InlineData("(take 5 '(1 2))", "(1 2)")]
    [InlineData("(take 0 '(1 2))", "()")]
    [InlineData("(take -1 '(1 2))", "()")]
    [InlineData("(take 2b '(1 2 3))", "(1 2)")]
    [InlineData("(take 99999999999999999999 '(1 2))", "(1 2)")]
    [InlineData("(take 2 nil)", "()")]
    [InlineData("(drop 2 '(1 2 3))", "(3)")]
    [InlineData("(drop 5 '(1 2))", "()")]
    [InlineData("(drop 0 '(1 2))", "(1 2)")]
    [InlineData("(drop -1 '(1 2))", "(1 2)")]
    [InlineData("(drop 2 nil)", "()")]
    [InlineData("(take 3 (drop 100 (numbers-from 0)))", "(100 101 102)")]
    public void TakeAndDrop(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    // nothing is read until an item is needed
    [InlineData("(def s (take 3 (lazy-seq (no-such-function)))) 'ok", "ok")]
    [InlineData("(def s (drop 3 (lazy-seq (no-such-function)))) 'ok", "ok")]
    [InlineData("(first (take 0 (lazy-seq (no-such-function))))", "nil")]
    // taking one item doesn't look for a second
    [InlineData("(take 1 (cons 1 (lazy-seq (no-such-function))))", "(1)")]
    public void TakeAndDrop_AreLazy(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void LongWalks_DoNotNest()
    {
        Assert.Equal("(100000)", Eval("(take 1 (drop 100000 (numbers-from 0)))", maxDepth: 10));
        Assert.Equal("5000", Eval("""
            (defn last-of [s] (if (empty? (rest s)) (first s) (last-of (rest s))))
            (last-of (take 5001 (numbers-from 0)))
            """, maxDepth: 10));
    }

    [Theory]
    [InlineData("(take 1)", "take takes exactly two arguments")]
    [InlineData("(drop 1 '() '())", "drop takes exactly two arguments")]
    [InlineData("(take 1.5 '())", "take: expected a whole number, got 1.5")]
    [InlineData("(drop '() 1)", "drop: expected a whole number, got ()")]
    [InlineData("(take 1 2)", "take: expected a list, got 2")]
    public void Rejects(string source, string message) => Fails(message, source);
}

public class MapAndFilterTests
{
    private const string Definitions = """
        (defn numbers-from [n] (lazy-seq (cons n (numbers-from (+ n 1)))))
        (defn square [n] (* n n))
        (defn large? [n] (> n 100000))
        """;

    private static string Eval(string source, int maxDepth = 100)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Definitions + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(map square '(1 2 3))", "(1 4 9)")]
    [InlineData("(map square nil)", "()")]
    [InlineData("(map first '((1 2) (3)))", "(1 3)")] // a builtin
    [InlineData("(map (fn [n] (def m (+ n 1)) m) '(1 2))", "(2 3)")]
    [InlineData("(take 4 (map square (numbers-from 0)))", "(0 1 4 9)")]
    [InlineData("(filter (fn [n] (> n 1)) '(1 2 3))", "(2 3)")]
    [InlineData("(filter large? '(1 2))", "()")]
    [InlineData("(filter first '((true) (false) (true 2)))", "((true) (true 2))")]
    [InlineData("(take 3 (filter (fn [n] (= 0 (- n (* 2 (int (/ n 2)))))) (numbers-from 1)))", "(2 4 6)")]
    [InlineData("(def factor 10) (map (fn [n] (* n factor)) '(1 2))", "(10 20)")]
    public void MapAndFilter(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void FilterSkipsManyItemsWithoutNesting() =>
        Assert.Equal("(100001 100002)", Eval("(take 2 (filter large? (numbers-from 0)))", maxDepth: 10));

    [Theory]
    [InlineData("(def s (map no-op (lazy-seq (no-such-function)))) 'ok")]
    [InlineData("(def s (filter no-op (lazy-seq (no-such-function)))) 'ok")]
    public void NothingIsReadUntilNeeded(string source) =>
        Assert.Equal("ok", Eval("(defn no-op [x] x)" + source));

    [Fact]
    public void TheFunctionRunsOncePerItem_AndOnlyForItemsRead()
    {
        // (check n) fails for 3, so reading the first two items must not call it for the third.
        const string check = "(defn check [n] (if (= n 3) (no-such-function) n)) (def s (map check '(1 2 3)))";

        Assert.Equal("(1 2)", Eval(check + "(take 2 s)"));
        Assert.Throws<EvalException>(() => Eval(check + "(take 3 s)"));
    }

    [Theory]
    [InlineData("(map 1 '())", "map: expected a function, got 1")]
    [InlineData("(filter nil '())", "filter: expected a function, got nil")]
    [InlineData("(map first 2)", "map: expected a list, got 2")]
    [InlineData("(filter first)", "filter takes exactly two arguments")]
    [InlineData("(first (map first '(1)))", "first: expected a list, got 1")]
    [InlineData("(first (map (fn [a b] a) '(1)))", "The function takes 2 argument(s) but was given 1")]
    [InlineData("(first (map (fn [n] (/ n 0)) '(1)))", "Division by zero")]
    public void Rejects(string source, string message)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }
}
