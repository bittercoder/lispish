using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What reading a collection allocates does not grow with its size.</summary>
public class CollectionCostTests
{
    private static long Allocated(int size, string code)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"""
            (def v (vec (range {size})))
            (def l (apply list v))
            (def s (set v))
            (def m (apply hash-map (range (* 2 {size}))))
            (def t (rest v))
            """);
        var parsed = Parser.Parse(code);
        return Allocations.Of(() => evaluator.Eval(parsed));
    }

    [Theory]
    [InlineData("(count v)")]
    [InlineData("(count l)")]
    [InlineData("(count s)")]
    [InlineData("(count m)")]
    [InlineData("(count t)")]
    [InlineData("(.Count v)")]
    [InlineData("(.Count l)")]
    [InlineData("(.Count s)")]
    [InlineData("(.Count m)")]
    [InlineData("(nth v 5)")]
    [InlineData("(get v 5)")]
    [InlineData("(last v)")]
    [InlineData("(empty? s)")]
    [InlineData("(empty? m)")]
    [InlineData("(first s)")]
    [InlineData("(first m)")]
    [InlineData("(let [[a b] v] a)")]
    [InlineData("(rest m)")]
    [InlineData("(rest s)")]
    [InlineData("(first (rest (rest m)))")]
    [InlineData("(first (rest (rest s)))")]
    [InlineData("(count (rest m))")]
    [InlineData("(count (rest s))")]
    [InlineData("(empty? (rest s))")]
    [InlineData("(nth m 2)")]
    [InlineData("(nth s 2)")]
    [InlineData("(map first m)")]
    [InlineData("(first (map first m))")]
    [InlineData("(first (map inc s))")]
    [InlineData("(first (filter some? s))")]
    [InlineData("(let [[a b] s] a)")]
    [InlineData("(.Any v)")]
    [InlineData("(.Any m)")]
    [InlineData("(.LongCount s)")]
    public void TheCostDoesNotGrowWithTheSize(string code) =>
        Assert.InRange(Allocated(10_000, code), 0, Allocated(10, code) + 1_000);

    [Theory]
    [InlineData("(count [])", "0")]
    [InlineData("(count (rest [1]))", "0")]
    [InlineData("(count (cons 0 [1 2]))", "3")]
    [InlineData("(count (cons 0 (map inc [1 2])))", "3")]
    [InlineData("(.Count [1 2])", "2")]
    [InlineData("(.Count {:a 1})", "1")]
    [InlineData("(last [])", "nil")]
    [InlineData("(last [1 2])", "2")]
    [InlineData("(empty? #{})", "true")]
    [InlineData("(empty? {:a 1})", "false")]
    [InlineData("(first {})", "nil")]
    [InlineData("(first #{})", "nil")]
    [InlineData("(first {:a 1})", "[:a 1]")]
    public void TheAnswersAreAsTheyWere(string code, string expected)
    {
        using var evaluator = new Evaluator();
        Assert.Equal(expected, evaluator.EvalAll(code).ToSyntax());
    }

    [Theory]
    [InlineData("(.Any [])", "false")]
    [InlineData("(.Any #{1})", "true")]
    [InlineData("(.LongCount {:a 1})", "1")]
    [InlineData("(rest #{})", "()")]
    [InlineData("(rest #{1})", "()")]
    [InlineData("(rest {:a 1})", "()")]
    [InlineData("(let [m {:a 1 :b 2 :c 3}] (= (cons (first m) (rest m)) (map (fn [e] e) m)))", "true")]
    [InlineData("(let [s (set (range 100)) r (rest s)] [(count r) (= (cons (first s) r) (map (fn [x] x) s)) (= r (rest s))])", "[99 true true]")]
    public void AViewOfAMapOrSetReadsAsItsCopyDid(string code, string expected)
    {
        using var evaluator = new Evaluator();
        Assert.Equal(expected, evaluator.EvalAll(code).ToSyntax());
    }

    [Fact]
    public void AViewGivesTheSameItemsToEveryReader()
    {
        using var evaluator = new Evaluator();
        var view = (ISequence)evaluator.EvalAll("(rest (hash-map 1 2 3 4 5 6 7 8))");
        var read = Enumerable.Range(0, 8).AsParallel().Select(_ => Items(view)).ToList();

        Assert.Equal(3, read[0].Count);
        Assert.All(read, items => Assert.True(items.SequenceEqual(read[0], ReferenceEqualityComparer.Instance)));

        static System.Collections.Generic.List<SExprBase> Items(ISequence sequence)
        {
            var items = new System.Collections.Generic.List<SExprBase>();
            while (sequence.TryUncons(out var first, out sequence!)) items.Add(first);
            return items;
        }
    }

    [Theory]
    [InlineData("(byte 7)")]
    [InlineData("(System.Byte:Parse \"7\")")]
    public void AByteValueIsShared(string code)
    {
        using var evaluator = new Evaluator();
        Assert.Same(evaluator.EvalAll(code), evaluator.EvalAll(code));
    }

    [Fact]
    public void ACountIsStillAnIntegerInStrictMode()
    {
        Assert.Empty(Errors("(defn f [(v :type (Vector Integer)) (x :type (List Integer))] :returns Integer (+ (count v) (count x)))"));
        Assert.Single(Errors("(defn f [(v :type (Vector Integer))] :returns String (count v))"));
    }

    private static List<Finding> Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", "(language :types :strict)\n" + source)
            .Where(f => f.Severity == 1)];
}
