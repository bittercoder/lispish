namespace Lispish.Tests;

public class ExpectTests
{
    private const string Order = "(defrecord Order [(id :type Integer)]) ";

    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData("(expect Integer 1)", "1")]
    [InlineData("(expect (List Integer) (list 1 2))", "(1 2)")]
    [InlineData("(:more (expect {:id Integer} {:id 1 :more 2}))", "2")]
    [InlineData("(defenum E :on :off) (type-of (expect E :on))", "E")]
    [InlineData("(expect (or String nil) nil)", "nil")]
    public void Expect_gives_the_value_that_fits(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(expect Integer \"a\")", "expect: the value must be Integer, but is \"a\", a String")]
    [InlineData("(expect (List Integer) (list 1 \"a\"))", "expect: item 2 of the value must be Integer, but is \"a\", a String")]
    [InlineData("(expect {:id Integer} {})", "expect: the value is missing the key :id")]
    [InlineData("(expect Integr 1)", "unknown type Integr")]
    [InlineData("(expect Integer)", "expect expects (expect type value)")]
    [InlineData("(matches? Integer)", "matches? expects (matches? type value)")]
    [InlineData("(explain Integer)", "explain expects (explain type value)")]
    [InlineData("(fits? Integer)", "fits? expects (fits? type other)")]
    public void What_does_not_fit_fails(string code, string message) => Assert.Equal(message, Fails(code));

    [Theory]
    [InlineData("(matches? Integer 1)", "true")]
    [InlineData("(matches? (List Integer) (list 1 \"a\"))", "false")]
    [InlineData("(matches? (List Integer) (list))", "true")]
    [InlineData(Order + "(matches? (List Order) (list (Order 1)))", "true")]
    [InlineData("(matches? (Seq Integer) (rest [1 2 3]))", "true")]
    [InlineData("(matches? (Seq Integer) (cons 1 (rest [1 2 \"c\"])))", "false")]
    [InlineData("(matches? (Vector Integer) [1 \"a\"])", "false")]
    public void Matches_says_whether_a_value_fits(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(explain Integer 1)", "()")]
    [InlineData("(def found (first (explain Integer \"a\"))) (list (:at found) (:expected found) (:got found) (:type found))",
        "([] Integer \"a\" String)")]
    [InlineData("(map :at (explain (List Integer) (list 1 \"a\" 2 :b)))", "([1] [3])")]
    [InlineData("(map :at (explain (List {:total Decimal}) (list {:total 1M} {:total \"x\"})))", "([1 :total])")]
    [InlineData("(map :missing (explain {:id Integer :name String} {}))", "(:id :name)")]
    [InlineData("(map :meant (explain {:total Integer} {:totl 1}))", "(:totl)")]
    [InlineData("(map :meant (explain (one-of :light :dark) :drak))", "(:dark)")]
    public void Explain_lists_what_does_not_fit(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(fits? Integer Number)", "true")]
    [InlineData("(fits? Number Integer)", "false")]
    [InlineData("(fits? (List Integer) (Seq Number))", "true")]
    [InlineData("(fits? {:a Integer :b String} {:a Number})", "true")]
    [InlineData(Order + "(fits? Order Order)", "true")]
    [InlineData("(defunion Shape (Circle r) (Square s)) (fits? Circle Shape)", "true")]
    public void Fits_compares_two_types(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn all [] (lazy-seq (cons 1 (lazy-seq (cons 2 (list)))))) (expect (LazySeq Integer) (all))", "(1 2)")]
    // Items that are not used are not checked, so an endless sequence is taken.
    [InlineData("(defn f [(xs :type (Seq Integer))] (first xs)) (f (cons 1 (map (fn [x] \"a\") (list 1))))", "1")]
    [InlineData("(defn f [(xs :type (LazySeq Integer))] (first xs)) (f (range))", "0")]
    public void A_lazy_sequence_is_checked_as_it_is_used(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn f [(xs :type (LazySeq Integer))] (count xs)) (f (map (fn [x] (if (= x 2) \"b\" x)) (list 1 2 3)))",
        "f: item 2 of xs must be Integer, but is \"b\", a String")]
    [InlineData("(count (expect (Seq Integer) (map (fn [x] \"b\") (list 1))))",
        "expect: item 1 of the value must be Integer, but is \"b\", a String")]
    public void A_lazy_item_that_does_not_fit_fails_when_it_is_used(string code, string message) => Assert.Equal(message, Fails(code));

    [Theory]
    [InlineData("(def m (expect (Map Keyword Integer) {:a 1})) (matches? (Map Keyword Integer) (assoc m :b \"x\"))", "false")]
    [InlineData("(def m (expect (Map Keyword Integer) {:a 1})) (matches? (Map Keyword Integer) (conj m [:b 2]))", "true")]
    [InlineData("(def s (expect (Set Integer) #{1})) (matches? (Set Integer) (conj s \"x\"))", "false")]
    // A test may answer differently the next time, so it is asked again.
    [InlineData("(def a (atom true)) (def xs (list 1)) (defn ok? [n] @a) (defn f [] (matches? (List (where Integer ok? \"ok\")) xs)) "
        + "(def before (f)) (reset! a false) (list before (f))", "(true false)")]
    [InlineData("(def a (atom true)) (defconstraint ok :on Integer [] :check (fn [n] @a) :error (fn [n] \"ok\")) (def xs (list 1)) "
        + "(defn f [] (matches? (List (Integer :ok)) xs)) (def before (f)) (reset! a false) (list before (f))", "(true false)")]
    [InlineData("(def xs (list 1 2)) (list (matches? (List Integer) xs) (matches? (List String) xs))", "(true false)")]
    [InlineData("(def xs (list 1 2)) (defrecord P [x]) (def ps (list (P 1))) (def before (matches? (List P) ps)) "
        + "(defrecord P [x]) (list before (matches? (List P) ps))", "(true false)")]
    public void A_remembered_check_answers_as_a_new_one_would(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(assoc (expect (Map Keyword Integer) {:a 1}) :b 2)", true)]
    [InlineData("(assoc (expect (Map Keyword Integer) {:a 1}) :b \"x\")", false)]
    [InlineData("(dissoc (expect (Map Keyword Integer) {:a 1}) :a)", true)]
    [InlineData("(conj (expect (Map Keyword Integer) {:a 1}) [:b 2])", true)]
    [InlineData("(conj (expect (Set Integer) #{1}) 2)", true)]
    [InlineData("(conj (expect (Set Integer) #{1}) \"x\")", false)]
    [InlineData("(disj (expect (Set Integer) #{1}) 1)", true)]
    public void A_changed_dictionary_or_set_keeps_its_mark_if_what_is_added_fits(string code, bool marked)
    {
        using var evaluator = new Evaluator();

        var changed = evaluator.EvalAll(code);

        object items = changed is MapValue map ? map.Items : ((SetValue)changed).Items;
        Assert.Equal(marked, Remembered.MarkOf(items) is not null);
    }

    [Theory]
    // Each call of the producer is checked, and another layer for each would make this overflow.
    [InlineData("(defn nats [n] :returns (LazySeq Integer) (lazy-seq (cons n (nats (+ n 1))))) (first (drop 100000 (nats 0)))", "100000")]
    [InlineData("(defn-async give [v] v) (defn-async f [x] (expect (List Integer) (await (give x)))) (await (f (list 1)))", "(1)")]
    [InlineData("(defn-async give [v] v) (defn-async f [x] (matches? {:a Integer} (await (give x)))) (await (f {:a 1}))", "true")]
    [InlineData("(defunion Shape (Circle r) (Square s)) (list (fits? (List Circle) (List Shape)) (fits? Circle (or Shape nil)))",
        "(true true)")]
    [InlineData("(def v (expect (Vector Integer) [1])) (matches? (Vector Integer) (conj v \"x\"))", "false")]
    public void What_review_found_holds(string code, string expected) => Assert.Equal(expected, Run(code));

    [Fact]
    public void A_recursion_over_a_list_checks_each_item_once()
    {
        var checks = 0;
        var item = new DeclaredType("Item", null, new Symbol("item?"));
        var type = new NamedType("List", item);
        var list = new List([.. Enumerable.Range(0, 10_000).Select(i => (SExprBase)new IntValue(i))]);

        for (var rest = list; !rest.IsEmpty; rest = rest.Rest)
            Assert.True(TypeRules.Accepts(rest, type, (_, _) => ++checks > 0));
        Assert.True(TypeRules.Accepts(List.Cons(new IntValue(-1), list), type, (_, _) => ++checks > 0));

        Assert.Equal(10_001, checks);
    }

    [Fact]
    public void A_vector_and_its_tails_are_checked_once()
    {
        var checks = 0;
        var type = new NamedType("Seq", new DeclaredType("Item", null, new Symbol("item?")));
        ISequence rest = new VectorValue([.. Enumerable.Range(0, 100).Select(i => (SExprBase)new IntValue(i))]);

        while (rest.TryUncons(out _, out var next))
        {
            Assert.True(TypeRules.Accepts((SExprBase)rest, type, (_, _) => ++checks > 0));
            rest = next;
        }

        Assert.Equal(100, checks);
    }
}
