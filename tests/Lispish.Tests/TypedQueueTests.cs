using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>A queue of lispish.stm that says what it holds.</summary>
public sealed class TypedQueueTests
{
    private const string Queues = """
        (require lispish.stm :as stm)
        (def words (stm/queue-of String))
        (def numbers (stm/queue-of Integer 10))
        (def loose (stm/queue))

        """;

    private static List<Finding> Errors(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Queues + source)
            .Where(f => f.Severity == 1)
    ];

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Queues + source).ToSyntax();
    }

    private static EvalException Fails(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(Queues + source));
    }

    [Theory]
    [InlineData("(defn f [] :returns Integer (+ 1 (stm/take! numbers)))")]
    [InlineData("(defn f [] :returns Integer (stm/put! numbers 1) (+ 1 (stm/take! numbers)))")]
    [InlineData("(defn f [(q :type (stm/Queue Integer))] :returns Integer (+ 1 (stm/take! q)))\n(defn g [] :returns Integer (f numbers))")]
    [InlineData("(defn f [(q :type stm/Queue)] :returns Integer (stm/size q))\n(defn g [] :returns Integer (+ (f words) (f loose)))")]
    [InlineData("(defn f [] :returns nil (stm/put! loose 1) (stm/put! loose \"a\"))")]
    public void A_typed_queue_is_known_to_strict_mode(string source) => Assert.Empty(Errors(source));

    [Theory]
    [InlineData("(defn f [] :returns nil (stm/put! words 5))")]
    [InlineData("(defn f [(q :type (stm/Queue String))] :returns nil (stm/put! q 5))")]
    [InlineData("(defn f [] :returns Integer (+ 1 (stm/take! words)))")]
    [InlineData("(defn f [(q :type (stm/Queue String))] :returns nil nil)\n(defn g [] :returns nil (f loose))")]
    [InlineData("(defn f [(q :type (stm/Queue Number))] :returns nil nil)\n(defn g [] :returns nil (f numbers))")]
    [InlineData("(defn f [(q :type (stm/Queue String))] :returns nil nil)\n(defn g [] :returns nil (f numbers))")]
    public void A_value_that_the_queue_does_not_hold_is_reported(string source) => Assert.Single(Errors(source));

    [Theory]
    [InlineData("(stm/put! words \"a\") (stm/take! words)", "\"a\"")]
    [InlineData("(stm/put! numbers 1) (stm/size numbers)", "1")]
    [InlineData("(stm/put! loose 1) (stm/put! loose \"a\") (stm/size loose)", "2")]
    [InlineData("(matches? (stm/Queue String) words)", "true")]
    [InlineData("(matches? (stm/Queue String) loose)", "false")]
    [InlineData("(matches? (stm/Queue Number) numbers)", "false")]
    [InlineData("(matches? stm/Queue numbers)", "true")]
    [InlineData("(stm/queue? words)", "true")]
    public void A_queue_takes_what_is_of_its_type(string source, string result) => Assert.Equal(result, Run(source));

    [Theory]
    [InlineData("(stm/put! words (first [5]))")]
    [InlineData("(defn f [x] (stm/put! words x))\n(f 5)")]
    [InlineData("(stm/put! numbers (first [\"a\"]))")]
    public void A_value_of_another_type_is_refused_when_put(string source) => Assert.Contains("put!", Fails(source).Message);

    [Fact]
    public void A_keyword_put_into_a_queue_of_an_enum_is_converted_as_an_argument_is() =>
        Assert.Equal("Color", Run("(defenum Color :red :green)\n(def q (stm/queue-of Color))\n(stm/put! q :red)\n(type-of (stm/take! q))"));

    [Fact]
    public void A_keyword_put_into_a_queue_of_an_enum_is_clean_in_strict_mode() =>
        Assert.Empty(Errors("(defenum Color :red :green)\n(def q (stm/queue-of Color))\n(defn f [] :returns nil (stm/put! q :red))"));

    [Fact]
    public void A_lazy_item_of_a_queued_sequence_is_checked_as_it_is_used()
    {
        const string source = "(def q (stm/queue-of (Seq Integer)))\n(stm/put! q (map (fn [x] \"a\") [1]))\n";
        Assert.Equal("1", Run(source + "(stm/size q)"));
        Assert.Contains("put!", Fails(source + "(first (stm/take! q))").Message);
    }

    [Fact]
    public void A_refused_item_is_not_in_the_queue() =>
        Assert.Equal("0", Run("(try (stm/put! words (first [5])) (catch System.Exception _ nil))\n(stm/size words)"));

    [Fact]
    public void What_a_queue_holds_can_only_be_added_by_put() =>
        Assert.Contains("expected a map", Fails("(:items words)").Message);

    [Theory]
    [InlineData("(defn f<A> [(q :type (stm/Queue A)) & (xs :type A)] :returns nil nil)\n(defn g [] :returns nil (f words \"a\" 5))", 1)]
    [InlineData("(defn f<A> [(q :type (stm/Queue A)) (xs :type (Vector A))] :returns nil nil)\n(defn g [] :returns nil (f words [1 2]))", 1)]
    [InlineData("(defn f<A> [(q :type (stm/Queue (Vector A)))] :returns nil nil)\n(defn g [] :returns nil (f (stm/queue-of (Vector Integer))))", 0)]
    [InlineData("(defn f [(q :type (stm/Queue (or Integer String)))] :returns nil nil)\n(defn g [] :returns nil (f (stm/queue-of (or String Integer))))", 0)]
    [InlineData("(defrecord Queue [(n :type Integer)])\n(defrecord Held [(q :type (or Queue nil))])\n(defn g [] :returns Held (Held (Queue 1)))", 0)]
    public void A_queue_type_is_compared_by_what_it_means(string source, int errors) => Assert.Equal(errors, Errors(source).Count);

    [Theory]
    [InlineData("(defn f<A> [(q :type (stm/Queue (Vector A)))] :returns Integer 1)\n(f (stm/queue-of (Vector Integer)))")]
    [InlineData("(defn f [(q :type (stm/Queue (or Integer String)))] :returns Integer 1)\n(f (stm/queue-of (or String Integer)))")]
    public void A_queue_of_the_same_type_is_taken_as_the_program_runs(string source) => Assert.Equal("1", Run(source));

    [Theory]
    [InlineData("(defn f [(q :type (stm/Queue String Integer))] nil)")]
    [InlineData("(require lispish.stm :refer (Queue))\n(defn f [(q :type (Queue String Integer))] nil)")]
    public void A_queue_type_takes_one_type(string source) => Assert.Contains("takes one type", Fails(source).Message);
}
