using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What the keys and values of a mutable dictionary are declared to be.</summary>
public sealed class TypeDictionaryTests
{
    private const string Wanted = """
        (language :types :strict)
        (defn text [(s :type String)] :returns String s)
        (defn whole [(n :type Integer)] :returns Integer n)

        """;

    private static List<string> Found(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Wanted + code)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    private static string Run(string code) => new Evaluator().EvalAll(code).ToSyntax();

    private const string Scores = "(def scores (mutable-dict (String Int64))) ";

    private const string Declared = "(defn f [(d :type (MutableDictionary String Integer))] ";

    [Theory]
    [InlineData(Scores + "(defn f [] :returns Any (put! scores 5 1))")]
    [InlineData(Scores + "(defn f [] :returns Any (put! scores \"a\" \"x\"))")]
    [InlineData(Declared + ":returns Any (put! d :a 1))")]
    [InlineData(Declared + ":returns Any (put! d \"a\" \"x\"))")]
    [InlineData("(defn f [(d :type System.Collections.Generic.Dictionary<String,Int64>)] :returns Any (put! d \"a\" \"x\"))")]
    [InlineData("(def (d :type (MutableDictionary Keyword String)) (mutable-dict)) (defn f [] :returns Any (put! d :a 1))")]
    [InlineData("(def (d :type (MutableDictionary String Integer)) (mutable-dict (\"a\" \"x\")))")]
    [InlineData(Declared + ":returns String (text (get d \"a\" 0)))")]
    [InlineData(Declared + ":returns Integer (whole (get d \"a\")))")]
    public void A_wrong_use_of_a_dictionary_is_reported(string code) => Assert.NotEmpty(Found(code));

    [Theory]
    [InlineData(Scores + "(defn f [] :returns Integer (do (put! scores \"a\" 1) (whole (get scores \"a\" 0))))")]
    [InlineData(Declared + ":returns Integer (do (put! d \"a\" 1) (whole (get d \"a\" 0))))")]
    [InlineData(Declared + ":returns (or Integer nil) (get d \"a\"))")]
    [InlineData(Declared + ":returns Integer (.Count d))")]
    [InlineData(Declared + ":returns Boolean (has? d \"a\"))")]
    [InlineData(Declared + ":returns Integer (count d))")]
    [InlineData(Declared + ":returns Any (map (fn [p] (.Key p)) d))")]
    [InlineData(Declared + ":returns Any d) (defn g [] :returns Any (f (mutable-dict)))")]
    [InlineData(Declared + ":returns Any d) (defn g [] :returns Any (f (mutable-dict (String Int64))))")]
    [InlineData(Declared + ":returns System.Collections.IDictionary d)")]
    [InlineData("(def (d :type (MutableDictionary String Integer)) (mutable-dict (\"a\" 1)))")]
    [InlineData("(def (d :type System.Collections.Generic.Dictionary<String,Int64>) (mutable-dict (\"a\" 1))) " + Declared + ":returns Any d) (defn g [] :returns Any (f d))")]
    [InlineData("(def d (mutable-dict (Object Object))) (defn f [] :returns Any (put! d :a nil))")]
    [InlineData("(defn f<V> [(d :type (MutableDictionary String V))] :returns (or V nil) (get d \"a\")) (defn g [] :returns Integer (whole (?? (f (mutable-dict (String Int64))) 0)))")]
    [InlineData("(defn f [(d :type System.Collections.Generic.Dictionary<String,String>)] :returns Any (put! d \"a\" nil))")]
    // What the dictionary starts with says nothing of what it may hold later.
    [InlineData("(def d (mutable-dict (\"a\" 1))) (defn f [] :returns Any (put! d :b \"x\"))")]
    [InlineData("(def (k :type String) \"a\") (def (v :type Integer) 1) (def d (mutable-dict (k v))) (defn f [] :returns Any (put! d :b \"x\"))")]
    public void A_right_use_of_a_dictionary_is_not_reported(string code) => Assert.Empty(Found(code));

    [Theory]
    [InlineData("(matches? (MutableDictionary String Integer) (mutable-dict (\"a\" 1)))", "true")]
    [InlineData("(matches? (MutableDictionary String Integer) (mutable-dict (String Int64)))", "true")]
    [InlineData("(matches? (MutableDictionary String Integer) (mutable-dict (\"a\" \"b\")))", "false")]
    [InlineData("(matches? (MutableDictionary Keyword Any) (mutable-dict (:a 1) (:b \"x\")))", "true")]
    [InlineData("(matches? (MutableDictionary String String) (mutable-dict (String String) (\"a\" nil)))", "false")]
    [InlineData("(matches? (MutableDictionary String Integer) {\"a\" 1})", "false")]
    [InlineData("(matches? MutableDictionary (mutable-dict))", "true")]
    [InlineData("(matches? MutableDictionary {})", "false")]
    [InlineData("(let [d (mutable-dict) first (matches? (MutableDictionary String Integer) d)] (put! d 1 2) [first (matches? (MutableDictionary String Integer) d)])", "[true false]")]
    [InlineData("(matches? (MutableDictionary String (or String nil)) (mutable-dict (String String) (\"a\" nil)))", "true")]
    [InlineData("(matches? (MutableDictionary String Keyword) (mutable-dict (String String) (\"a\" \"b\")))", "false")]
    public void A_dictionary_is_checked_for_what_it_holds_now(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(.Count (mutable-dict (String Int64) (\"a\" 1)))", "1")]
    [InlineData("(.Count (mutable-set String \"a\"))", "1")]
    [InlineData("(.Count (mutable-dict (String Integer) (\"a\" 1)))", "1")]
    [InlineData("(.Count (mutable-dict (Keyword Vector) (:a [1])))", "1")]
    public void The_types_of_a_collection_may_have_Lispish_names(string code, string expected) => Assert.Equal(expected, Run(code));

    [Fact]
    public void A_record_named_MutableDictionary_is_still_a_type() =>
        Assert.Equal("1", Run("(defrecord MutableDictionary [n]) (defn f [(t :type MutableDictionary)] (:n t)) (f (MutableDictionary 1))"));
}
