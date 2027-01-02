using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What a test leaves of a type, how long that lasts, and what branches of different queues give.</summary>
[LooseByDefault]
public sealed class NarrowingSoundnessTests
{
    private const string Prelude = """
        (language :types :strict)
        (require lispish.stm :as stm)
        (defrecord Order [(id :type Integer)])
        (defn text [(s :type String)] :returns Integer 1)
        (defn number [(n :type Integer)] :returns Integer 1)
        (defn word [(k :type Keyword)] :returns Integer 1)
        (defn clear [(d :type (MutableDictionary Keyword String))] :returns Any (.Remove d :k))

        """;

    private static List<string> Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Prelude + source)
            .Where(f => f.Severity == 1).Select(f => f.Whole?.Text ?? f.Message)
            .Where(m => !m.EndsWith("needs to know what it returns", StringComparison.Ordinal))];

    [Theory]
    // A member that may pass is kept.
    [InlineData("(defn f [(x :type (or (List Integer) (Seq String)))] (if (list? x) (count x) 0))")]
    [InlineData("(defn f [(x :type (or Int32 Ratio))] (if (matches? Integer x) (number x) 0))")]
    // A number of another type can equal a value of a one-of.
    [InlineData("(defn f [(x :type (or (one-of 1 2) Symbol))] (if (= x 1.0) (number x) 0))")]
    // What is read of a dictionary that has been written to is not narrowed.
    [InlineData("(defn f [(d :type (MutableDictionary Keyword String))] (if (nil? (get d :k)) (do (put! d :k \"a\") (?? (get d :k) \"\")) 0))")]
    // A record can't change, whatever is called.
    [InlineData("(defrecord Note [(body :type (or String nil))])\n(defn f [(n :type Note)] (when (some? (:body n)) (println \"x\") (text (:body n))))")]
    [InlineData("(defn f [(x :type (or String nil))] (if (some? x) (text x) 0))\n(defn g [] (let [x 1] (set! x 2) 3))")]
    // A function with a declared parameter writes nothing by declaring it.
    [InlineData("(defn f [(d :type (MutableDictionary Keyword String))] (when (some? (get d :k)) (number 1) (text (get d :k)) (text (get d :k))))")]
    // Neither of two records can change.
    [InlineData("(defrecord Note [(body :type (or String nil))])\n(defrecord Memo [(body :type (or String nil))])\n(defn f [(n :type (or Note Memo))] (when (some? (:body n)) (println! \"x\") (text (:body n))))")]
    // A local by the same spelling leaves the guard of the global in place.
    [InlineData("(defn env [] :returns (or String nil) nil)\n(def y (env))\n(unless (some? y) (raise-error \"no\"))\n(defn g [] (def y 1) y)\n(text y)")]
    // The name defined again is another value.
    [InlineData("(defn env [] :returns (or String nil) nil)\n(def y (env))\n(unless (nil? y) (raise-error \"no\"))\n(def y \"a\")\n(text y)")]
    public void Code_that_runs_is_not_reported(string code) => Assert.Empty(Errors(code));

    [Theory]
    [InlineData("(defn f [(x :type (or (List Integer) (Seq String) nil))] (if (list? x) (number x) 0))", "Seq")]
    [InlineData("(defn f [(x :type (or (one-of 1 2) Symbol))] (if (= x 1.0) (word x) 0))", "Keyword")]
    [InlineData("(defn f [(x :type (or Order String))] (if (Order? x) (text x) 0))", "Order")]
    [InlineData("(defn f [(d :type (MutableDictionary Keyword String))] (if (some? (get d :k)) (do (clear d) (text (get d :k))) 0))", "nil")]
    [InlineData("(defn f [(d :type (MutableDictionary Keyword String))] (when (some? (get d :k)) (fn [] (text (get d :k)))))", "nil")]
    [InlineData("(defn put [(a :type Atom)] :returns Any (reset! a \"x\"))\n(defn f [(a :type Atom)] (if (matches? (Atom Integer) a) (do (put a) (number (deref a))) 0))", "number")]
    [InlineData("(defn g [] (let [x 1] (set! x 2) 3))\n(defn f [(x :type (or String nil))] (text x))", "nil")]
    [InlineData("(defn f [(x :type (or String nil))] (set! x nil) (text x))", "nil")]
    [InlineData("(defn f [(x :type (or String nil))] (if (some? x) (do (set! x nil) (text x)) 0))", "nil")]
    [InlineData("(defn f [(a :type (stm/Queue Integer)) (b :type (stm/Queue String)) (c :type Keyword)] (word (if true a b)))", "Queue")]
    [InlineData("(defn f [(d :type (MutableDictionary Keyword String))] (when (and (some? (get d :k)) (do (.Remove d :k) true)) (text (get d :k))))", "nil")]
    [InlineData("(defn f [(d :type (MutableDictionary Keyword String))] (let [wipe (fn [k] (.Remove d k))] (when (some? (get d :k)) (for-each wipe (list :k)) (text (get d :k)))))", "nil")]
    [InlineData("(defn g [] (let [text 1] (set! text 2) 3))\n(defn f [] (text 5))", "Integer")]
    [InlineData("(defrecord Memo [(id :type Integer)])\n(defmacro Memo? [x] true)\n(defn f [(x :type (or Memo String))] (if (Memo? x) (text x) 0))", "text")]
    public void A_wrong_value_is_reported(string code, string said) => Assert.Contains(said, Assert.Single(Errors(code)));

    // Only the record's own predicate says that a value is the record.
    [Fact]
    public void A_predicate_of_the_programs_own_does_not_narrow_to_the_record() =>
        Assert.DoesNotContain("Order", Assert.Single(
            Errors("(defn Order? [x] true)\n(defn f [(x :type (or Order String))] (if (Order? x) (text x) 0))"))
            .Replace("x may be another type", "", StringComparison.Ordinal));
}
