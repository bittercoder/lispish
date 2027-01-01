using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of values whose types are worked out from what goes through calls.</summary>
public sealed class TypeInferenceTests
{
    private const string Shop = """
        (defrecord Order [(id :type Int32) (total :type Decimal) (note :type String) (paid :type Boolean)])
        (defrecord Customer [(name :type String)])
        (defn add-up [(xs :type (Seq Number))] :returns Number (reduce + 0 xs))
        (defn ship [(o :type Order)] o)
        (defn label [(s :type String)] s)
        (defn demo [(all :type (List Order)) (people :type (List Customer))]

        """;

    private static List<string> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is "wrong-type" or "unknown-type").Select(f => f.Whole?.Text ?? f.Message)
    ];

    [Theory]
    [InlineData("(add-up (map :total all))")]
    [InlineData("(add-up (map (fn [o] (:total o)) (filter :paid all)))")]
    [InlineData("(ship (first all))")]
    [InlineData("(add-up (first all))")]
    [InlineData("(ship (first (reverse (filter :paid (take 2 all)))))")]
    [InlineData("(add-up (map (fn [a b] (+ a b)) [1 2] [3 4]))")]
    [InlineData("(map (fn [e] e) {:a 1})")]
    [InlineData("(add-up (map inc [1 2 3]))")]
    [InlineData("(add-up [(reduce + 0 (map :total all))])")]
    [InlineData("(add-up (list (reduce (fn [sum o] (+ sum (:total o))) 0 all)))")]
    [InlineData("(label (str (first all)))")]
    [InlineData("(ship (first (conj [] (first all))))")]
    [InlineData("(let [xs (map :note all)] (map label xs))")]
    [InlineData("(map (fn [o] (label (:note o))) all)")]
    [InlineData("(label (first (map :anything (vals {:a 1}))))")]
    [InlineData("(ship (first (map identity all)))")]
    [InlineData("(map :total (map (fn [o] o) all))")]
    public void Nothing_is_said_of_what_can_fit(string body) => Assert.Empty(Found(Shop + body + ")"));

    [Theory]
    [InlineData("(add-up (map :note all))", "add-up: xs must be (Seq Number), but was given (map :note all), which is (LazySeq String)")]
    [InlineData("(add-up (map (fn [o] (:note o)) (filter :paid all)))",
        "add-up: xs must be (Seq Number), but was given (map (fn [o] (:note o)) (filter :paid all)), which is (LazySeq String)")]
    [InlineData("(ship (first people))", "ship: o must be Order, but was given (first people), which is (or Customer nil)")]
    [InlineData("(label (reduce + 0 (map :total all)))",
        "label: s must be String, but was given (reduce + 0 (map :total all)), which is a Number")]
    [InlineData("(map :totl all)", "Order has no key :totl")]
    [InlineData("(map (fn [o] (:totl o)) all)", "Order has no key :totl")]
    [InlineData("(map (fn [c] c) (:note (first all)))",
        "map: coll must be a sequence or nil, but was given (:note (first all)), which is a String")]
    [InlineData("(map ship people)", "map: ship takes an Order, but is given a Customer")]
    [InlineData("(filter (fn [p] (:name p)) people)",
        "filter: pred must give Boolean, but (fn [p] (:name p)) gives String")]
    [InlineData("(filter :total all)", "filter: pred must give Boolean, but :total gives Decimal")]
    [InlineData("(let [notes (map :note all)] (add-up notes))",
        "add-up: xs must be (Seq Number), but was given notes, which is (LazySeq String)")]
    [InlineData("(map (fn [o] (ship (:note o))) all)", "ship: o must be Order, but was given (:note o), which is a String")]
    [InlineData("(ship (:name (first people)))", "ship: o must be Order, but was given (:name (first people)), which is a String")]
    [InlineData("(let [x (label 1)] x)", "this is an Integer")]
    public void A_value_that_can_never_fit_is_said(string body, string message) =>
        Assert.Equal(message, Assert.Single(Found(Shop + body + ")")));

    [Theory]
    [InlineData("(defrecord Unit [])\n(:x (Unit))", 1)]
    [InlineData("(defrecord R (:meta (since \"1\")) [a])\n(:a (R 1))", 0)]
    [InlineData("(inc (reduce (fn [best x] (if (or (nil? best) (> x best)) x best)) nil [1 2]))", 0)]
    [InlineData("(defn say [a b] \"x\")\n(defn n [(x :type String)] x)\n(n (reduce say 0 [1 2]))", 0)]
    [InlineData("(defn n [(o :type Keyword)] o)\n(reduce (fn [best o] (when (some? best) (n best)) o) nil [:a])", 0)]
    public void Edges_are_judged_as_they_should_be(string code, int count) => Assert.Equal(count, Found(code).Count);

    [Fact]
    public void A_functions_type_variables_carry_what_it_is_given()
    {
        const string Code = """
            (defn head<A> [(xs :type (List A))] :returns A (first xs))
            (defn number [(n :type Integer)] n)
            (number (head (list "a")))
            """;
        Assert.Contains("which is a String", Assert.Single(Found(Code)));
    }

    [Theory]
    [InlineData("(defn pick<A> [(a :type A) (b :type A)] :returns A a)\n(defn n [(x :type Boolean)] x)\n(n (pick 1 \"a\"))", 1)]
    [InlineData("(defn pick<A> [(a :type A) (b :type A)] :returns A a)\n(pick 1 \"a\")", 0)]
    [InlineData("(deftype Pair<A> (Tuple A A))\n(defn f [(p :type (Pair Integer))] p)", 0)]
    [InlineData("(require lispish.results)\n(defn f [(r :type (lispish.results/Result Integer))] r)", 0)]
    public void Conflicting_bindings_widen(string code, int count) => Assert.Equal(count, Found(code).Count);

    [Fact]
    public void No_error_names_a_type_variable()
    {
        var found = Assert.Single(Found("(defn n [(x :type Integer)] x)\n(n (filter (fn [a] true) []))"));
        Assert.Equal("n: x must be Integer, but was given (filter (fn [a] true) []), which is a lazy sequence", found);
    }
}
