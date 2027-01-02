namespace Lispish.Tests;

/// <summary>A function is held to the fn type it arrives at.</summary>
public sealed class HeldFunctionTests
{
    private const string Functions = """
        (defn one [(g :type (fn [Integer] Integer)) (x :type Any)] :returns Any (g x))
        (defn name-of [x] "a")
        (defn add [a b] (+ a b))

        """;

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Functions + source).ToSyntax();
    }

    private static string Fails(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(Functions + source)).Message;
    }

    [Theory]
    [InlineData("(one name-of 1)", "g must give an Integer, but name-of gave \"a\", a String")]
    [InlineData("(one inc \"a\")", "g takes an Integer as argument 1")]
    [InlineData("(one str 1)", "g must give an Integer, but str gave \"1\"")]
    [InlineData("(one add 1)", "g is called with 1 argument, but add takes 2")]
    [InlineData("(defn two [(g :type (fn [Integer] Integer))] :returns Any (g 1 2))\n(two add)", "g takes 1 argument, but was called with 2")]
    [InlineData("(defn two [(g :type (fn [Integer] Integer))] :returns Any (apply g [\"a\"]))\n(two inc)", "g takes an Integer")]
    [InlineData("(defn two [(g :type (fn [Integer] Integer))] :returns Any (first (map g [1])))\n(two name-of)", "g must give an Integer")]
    [InlineData("(defn two [(g :type (or (fn [Integer] Integer) nil))] :returns Any (g 1))\n(two name-of)", "g must give an Integer")]
    [InlineData("(deftype Step (fn [Integer] Integer))\n(defn two [(g :type Step)] :returns Any (g 1))\n(two name-of)", "g must give an Integer")]
    [InlineData("(defn two [(g :type (fn [& Integer] Integer))] :returns Any (g 1 \"a\"))\n(two +)", "g takes an Integer as argument 2")]
    [InlineData("(defn make [] :returns (fn [] Integer) (fn [] \"a\"))\n((make))", "the returned function must give an Integer")]
    [InlineData("(def (f :type (fn [Integer] Integer)) name-of)\n(f 1)", "def: f must give an Integer")]
    [InlineData("(def (f :type (fn [Integer] Integer)) inc)\n(set! f name-of)\n(f 1)", "set!: f must give an Integer")]
    [InlineData("((expect (fn [Integer] Integer) name-of) 1)", "must give an Integer")]
    [InlineData("(defrecord holder [(held :type (fn [Integer] Integer))])\n((:held (holder name-of)) 1)", "holder: held must give an Integer")]
    [InlineData("(defprotocol p (run [this (g :type (fn [Integer] Integer))]))\n(defrecord thing [])\n(extend thing p (run [this g] (g 1)))\n(run (thing) name-of)", "g must give an Integer")]
    // Tail calls keep what is still to be checked.
    [InlineData("(defn two [(g :type (fn [Integer] Integer))] :returns Any (g 1))\n(defn name-too [n] (name-of n))\n(two name-too)", "name-too gave \"a\"")]
    // Both types that it has been held to are checked.
    [InlineData("(defn narrow [(g :type (fn [Integer] Any))] :returns Any (g \"a\"))\n(defn wide [(g :type (fn [Any] Integer))] :returns Any (narrow g))\n(wide name-of)", "g takes an Integer")]
    [InlineData("(defn narrow [(g :type (fn [Integer] Any))] :returns Any (g 1))\n(defn wide [(g :type (fn [Any] Integer))] :returns Any (narrow g))\n(wide name-of)", "g must give an Integer")]
    public void A_held_function_is_checked_when_it_is_called(string source, string said) => Assert.Contains(said, Fails(source));

    [Theory]
    [InlineData("(one inc 1)", "2")]
    // What fits is unchanged: anything that can be called does.
    [InlineData("(matches? (fn [Integer] Integer) add)", "true")]
    [InlineData("(def f name-of)\n(if (matches? (fn [Integer] Integer) f) (f 1) 0)", "\"a\"")]
    [InlineData("(defn two [(g :type Function)] :returns Any (g 1))\n(two name-of)", "\"a\"")]
    [InlineData("(defn two [(g :type (fn [Any] Any))] :returns Any (g 1))\n(two name-of)", "\"a\"")]
    [InlineData("(defn two [(g :type (fn [& Any] Any))] :returns Any (g 1 2))\n(two add)", "3")]
    [InlineData("(defn two<A> [(g :type (fn [A] A))] :returns Any (g 1))\n(two name-of)", "\"a\"")]
    [InlineData("(defn two [(g :type (or (fn [Integer] Integer) Function))] :returns Any (g 1))\n(two name-of)", "\"a\"")]
    [InlineData("(defn two [(g :type (or (fn [Integer] Integer) (fn [String] String)))] :returns Any (g 1))\n(two name-of)", "\"a\"")]
    [InlineData("(def (f :type (fn [Integer] Integer)) inc)\n(= f inc)", "true")]
    [InlineData("(defenum Color :red :green)\n(defn two [(g :type (fn [] Color))] :returns Any (type-of (g)))\n(two (fn [] :red))", "Color")]
    // What a function passes to itself with recur is not checked against its caller's type.
    [InlineData("(defn two [(g :type (fn [Integer] Any))] :returns Any (g 1))\n(two (fn [x] (if (matches? Integer x) (recur \"b\") x)))", "\"b\"")]
    public void What_does_as_its_type_says_runs(string source, string result) => Assert.Equal(result, Run(source));

    private const string More = """
        (defrecord thing [])
        (defprotocol shown (label [x]))
        (extend thing shown (label [x] "a thing"))
        (defn keyed [(g :type (fn [&key {:n Integer}] Any))] :returns Any (g :n "a"))
        (defn keyed-well [(g :type (fn [&key {:n Integer}] Any))] :returns Any (g :n 1))
        (defn count-of [(g :type (fn [Any] Integer)) (x :type Any)] :returns Any (g x))
        (defn-async later [x] "a")

        """;

    [Theory]
    [InlineData("(keyed (fn [&key n] n))", "g takes an Integer as :n")]
    [InlineData("(count-of :name {:name \"a\"})", "g must give an Integer, but :name gave \"a\"")]
    [InlineData("(count-of {1 \"a\"} 1)", "g must give an Integer")]
    [InlineData("(count-of [\"a\"] 0)", "g must give an Integer")]
    [InlineData("(count-of #{\"a\"} \"a\")", "g must give an Integer")]
    [InlineData("((expect (fn [Any] Integer) :name) {:name \"a\"})", "must give an Integer")]
    [InlineData("(count-of label (thing))", "g must give an Integer, but label gave \"a thing\"")]
    [InlineData("(defn two [(g :type (fn [Any] Integer))] :returns Any (first (map g [(thing)])))\n(two label)", "g must give an Integer")]
    [InlineData("(defn two [(g :type (fn [Integer Integer] Any))] :returns Any (g 1 2))\n(two label)", "g is called with 2 arguments, but label takes 1")]
    [InlineData("(count-of later 1)", "g must give an Integer, but later gave")]
    [InlineData("(defn two [(g :type (fn [Integer] Any))] :returns Any (g \"a\"))\n(await (go (two later)))", "g takes an Integer")]
    [InlineData("(defn two [(g :type (fn [Integer] Any))] :returns Any (g \"a\"))\n(defn-async run [] (await (two later)))\n(await (run))", "g takes an Integer")]
    [InlineData("(def (f :type (fn [Integer] Any)) later)\n(defn-async run [] (await (f \"a\")))\n(await (run))", "f takes an Integer")]
    [InlineData("(defn two [(g :type (fn [Any Any Any] Any))] :returns Any (g 1 2 3))\n(two :name)", "g is called with 3 arguments, but :name takes 1 to 2")]
    [InlineData("(count-of {:a \"a\"} :a)", "but {...} gave")]
    public void Every_kind_of_function_is_held(string source, string said) => Assert.Contains(said, Fails(More + source));

    [Theory]
    [InlineData("(keyed-well (fn [&key n] n))", "1")]
    [InlineData("(count-of :n {:n 1})", "1")]
    [InlineData("(defn two [(g :type (or (fn [Any] Integer) Keyword))] :returns Any (type-of g))\n(two :name)", "Keyword")]
    [InlineData("(defn two [(g :type Function)] :returns Any (type-of g))\n(two [1])", "Vector")]
    [InlineData("(def (f :type (fn [Integer] Any)) later)\n(await (f 1))", "\"a\"")]
    // An event is taken off with the function that was put on, whether or not either was held.
    [InlineData("(def seen (atom 0))\n(defclass door (event Opened System.EventHandler) (method Open [this] void (raise-event this Opened System.EventArgs:Empty)))\n(defn note [sender e] (swap! seen inc))\n(defn off [d (g :type (fn [Any Any] Any))] (remove! (.Opened d) g))\n(def d (new door))\n(add! (.Opened d) note)\n(off d note)\n(.Open d)\n@seen", "0")]
    [InlineData("(defn two [(g :type (fn [&key {:size Integer}] Any))] :returns Any (g :by :size :size 1))\n(two (fn [&key size by] by))", ":size")]
    [InlineData("(defn-async down [(self :type (fn [Any Integer] Any)) (n :type Integer)] (if (= n 0) 0 (await (self self (dec n)))))\n(await (down down 100000))", "0")]
    [InlineData("(defn two [(g :type (fn [Any] Any)) (h :type (fn [Any] Integer))] :returns Any ((expect Function h) {:a 1}))\n(two inc :a)", "1")]
    public void Every_kind_of_function_still_runs(string source, string result) => Assert.Equal(result, Run(More + source));

    [Fact]
    public void A_function_that_goes_round_with_itself_is_held_only_once() => Assert.Equal("0", Run(
        "(defn down [(g :type (fn [Integer] Integer)) (n :type Integer)] :returns Integer (if (= n 0) (g n) (down g (dec n))))\n(down (fn [x] x) 100000)"));

    [Fact]
    public void A_held_function_keeps_what_is_said_of_it() => Assert.Equal("\"1\"", Run(
        "(defn old (:meta (since \"1\")) [x] x)\n(def (f :type (fn [Integer] Integer)) old)\n(:version (meta-of f since))"));
    [Theory]
    [InlineData("(defn f [(x :type (Vector (LazySeq (Atom Integer))))] :returns Any (first (nth x 0)))\n(f [(map identity [(atom \"s\")])])")]
    [InlineData("(defn f [(x :type {:all (Seq (Atom Integer))})] :returns Any (first (rest (:all x))))\n(f {:all (cons (atom 1) (map identity [(atom \"s\")]))})")]
    [InlineData("(defn f [(x :type (Atom (Vector (LazySeq (Atom Integer)))))] :returns Any (first (nth @x 0)))\n(f (atom [(map identity [(atom \"s\")])]))")]
    [InlineData("(defn f [(x :type (Vector (LazySeq (fn [Integer] Integer))))] :returns Any ((first (nth x 0)) 1))\n(f [(map identity [name-of])])")]
    public void A_lazy_sequence_inside_a_value_is_checked_as_it_is_used(string source) =>
        Assert.Contains("Integer", Fails(source));

    [Theory]
    // A function consed onto what has been checked is held too, whether that was lazy or not.
    [InlineData("(map identity [inc])")]
    [InlineData("(list inc)")]
    public void A_function_consed_onto_a_checked_sequence_is_held(string first) => Assert.Contains("name-of gave", Fails($"""
        (defn again [(gs :type (Seq (fn [Integer] Integer)))] :returns Any ((first gs) 1))
        (defn once [(gs :type (Seq (fn [Integer] Integer)))] :returns Any (again (cons name-of gs)))
        (once {first})
        """));

    [Fact]
    public void A_wrong_item_of_a_lazy_sequence_inside_a_value_is_said_to_be_there() => Assert.Contains("an item of x", Fails("""
        (defn f [(x :type (Vector (LazySeq (Atom Integer))))] :returns Any (first (nth x 0)))
        (f [(map identity [(atom "s")])])
        """));

    [Theory]
    [InlineData("(two (fn [a b] 1) d)")]
    // Nor does a call with the wrong number of arguments for the function.
    [InlineData("(two (fn [a] 1) d)")]
    public void A_refused_call_of_a_held_function_claims_no_atom(string call) => Assert.Equal("\"now\"", Run($"""
        (defn two [(g :type (fn [(Atom Integer) Integer] Any)) (a :type Any)] :returns Any (g a "x"))
        (def d (atom 1))
        (try {call} (catch System.Exception e nil))
        (reset! d "now")
        @d
        """));

    private const string Inside = """
        (defunion Box<T> (Box (item :type T)))
        (defn in-vector [(gs :type (Vector (fn [Integer] Integer)))] :returns Any ((nth gs 0) 1))
        (defn in-seq [(gs :type (Seq (fn [Integer] Integer)))] :returns Any ((first (rest gs)) 1))
        (defn in-box [(x :type (Box (fn [Integer] Integer)))] :returns Any ((:item x) 1))
        (defn in-shape [(x :type {:f (fn [Integer] Integer)})] :returns Any ((:f x) 1))
        (defn in-tuple [(x :type (Tuple (fn [Integer] Integer) Integer))] :returns Any ((nth x 0) 1))
        (defn in-map [(x :type (Map Keyword (fn [Integer] Integer)))] :returns Any ((:a x) 1))
        (defn in-atom [(x :type (Atom (fn [Integer] Integer)))] :returns Any (@x 1))
        (defn in-nested [(x :type (Atom (Vector (fn [Integer] Integer))))] :returns Any ((nth @x 0) 1))
        (defrecord holder [(all :type (Vector (fn [Integer] Integer)))])

        """;

    [Theory]
    [InlineData("(in-vector [name-of])", "an item of gs")]
    [InlineData("(in-seq [inc name-of])", "an item of gs")]
    [InlineData("(in-seq (list inc name-of))", "an item of gs")]
    [InlineData("(in-seq (cons inc (list name-of)))", "an item of gs")]
    [InlineData("(in-seq (map identity [inc name-of]))", "an item of gs")]
    [InlineData("(in-seq (cons inc [name-of]))", "an item of gs")]
    [InlineData("(in-box (Box name-of))", ":item of x")]
    [InlineData("(in-shape {:f name-of})", ":f of x")]
    [InlineData("(in-tuple [name-of 1])", "item 1 of x")]
    [InlineData("(in-map {:a name-of})", "a value of x")]
    [InlineData("(in-atom (atom name-of))", "the value of x")]
    [InlineData("(in-nested (atom [name-of]))", "an item of the value of x")]
    [InlineData("((nth (:all (holder [name-of])) 0) 1)", "an item of all")]
    [InlineData("((nth (expect (Vector (fn [Integer] Integer)) [name-of]) 0) 1)", "an item of the value")]
    public void A_function_inside_a_value_is_held(string call, string held) =>
        Assert.Contains($"{held} must give an Integer, but name-of gave", Fails(Inside + call));

    [Theory]
    [InlineData("(in-vector [inc])", "2")]
    // The copy holds functions that are equal to what it was given.
    [InlineData("(def all [inc])\n(= all (expect (Vector (fn [Integer] Integer)) all))", "true")]
    // A lookup is not made into a function there, as it would no longer be equal.
    [InlineData("(def all [:a])\n(= all (expect (Vector (fn [Any] Integer)) all))", "true")]
    // A choice that says nothing of a function wins.
    [InlineData("(defn two [(g :type (or (Vector (fn [Integer] Integer)) (Vector Function)))] :returns Any ((nth g 0) 1))\n(two [name-of])", "\"a\"")]
    // Passing on the rest of a sequence neither checks it again nor overflows.
    [InlineData("(defn all-of [(gs :type (Seq (fn [Integer] Integer))) (n :type Integer)] :returns Integer (if (empty? gs) n (all-of (rest gs) ((first gs) n))))\n(all-of (reduce (fn [v _] (conj v inc)) [] (range 5000)) 0)", "5000")]
    public void What_is_inside_a_value_keeps_what_it_was(string source, string result) =>
        Assert.Equal(result, Run(Inside + source));

}
