using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What a check says of the members of typed .NET collections, and of get on what has no keys.</summary>
public sealed class TypedCollectionCheckTests
{
    private static List<Finding> Errors(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity == 1)
    ];

    private const string Scores = "(def scores (mutable-dict (String Integer)))\n";
    private const string Made = "(def made (new System.Collections.Generic.Dictionary<string,int>))\n";
    private const string Declared = "(defn f [(d :type (MutableDictionary String Integer))] :returns nil ";

    [Theory]
    [InlineData(Scores + "(.Item scores 5)")]
    [InlineData(Scores + "(.Item scores \"a\" \"x\")")]
    [InlineData(Scores + "(.Add scores 1 2)")]
    [InlineData(Scores + "(.TryAdd scores \"a\" \"x\")")]
    [InlineData(Scores + "(set! (.Item scores \"a\") \"x\")")]
    [InlineData(Scores + "(set! (.Item scores 5) 1)")]
    [InlineData(Made + "(.Add made \"a\" \"x\")")]
    [InlineData(Made + "(put! made 1 2)")]
    [InlineData(Made + "(set! (.Item made \"a\") \"x\")")]
    [InlineData(Declared + "(.Add d \"a\" \"x\") nil)")]
    [InlineData(Declared + "(set! (.Item d \"a\") \"x\") nil)")]
    public void A_wrong_key_or_value_is_reported(string source) => Assert.Single(Errors(source));

    [Theory]
    [InlineData(Scores + "(.Add scores \"a\" 1)\n(set! (.Item scores \"b\") 2)\n(.Item scores \"a\")")]
    [InlineData(Made + "(.Add made \"a\" 1)\n(put! made \"b\" 2)\n(set! (.Item made \"c\") 3)")]
    [InlineData(Declared + "(.TryAdd d \"a\" 1) (set! (.Item d \"a\") 2) nil)")]
    [InlineData("(def d (mutable-dict))\n(.Add d 1 \"x\")\n(set! (.Item d :a) 2)")]
    public void A_right_key_and_value_are_not_reported(string source) => Assert.Empty(Errors(source));

    // .NET permits a nil value that the dictionary need not hold, and a type variable may stand for nil.
    [Theory]
    [InlineData("(defn f [(d :type (MutableDictionary String String))] :returns nil nil)\n(f (new System.Collections.Generic.Dictionary<string,string>))")]
    [InlineData("(def made (new System.Collections.Generic.Dictionary<string,string>))\n(defn f [(d :type (MutableDictionary String String))] :returns nil nil)\n(f made)")]
    [InlineData("(defn clear<V> [(d :type (MutableDictionary String V))] :returns nil (set! (.Item d \"a\") nil) nil)")]
    [InlineData("(def d (mutable-dict (String String)))\n(defn f [(x :type System.Collections.Generic.Dictionary<System.String,System.String>)] :returns nil nil)\n(f d)")]
    public void What_a_dictionary_may_take_is_not_reported(string source) => Assert.Empty(Errors(source));

    [Theory]
    [InlineData("(def l (new System.Collections.Generic.List<String>))\n(println (get l 0))")]
    [InlineData("(def l (new System.Collections.Generic.HashSet<String>))\n(println (get l \"a\"))")]
    [InlineData("(println (get (list 1 2) 0))")]
    [InlineData("(defn f [(l :type (List String))] :returns Any (get l 0))")]
    [InlineData("(defn f [(l :type (or (Array String) nil))] :returns Any (get l 0))")]
    public void Get_of_what_has_no_keys_is_reported(string source) => Assert.Single(Errors(source));

    [Theory]
    [InlineData("(def l (new System.Collections.Generic.List<String>))\n(println (nth l 0))")]
    [InlineData("(defn f [(l :type (Seq String))] :returns Any (get l 0))")]
    [InlineData("(defn f [(l :type (or (List String) (Vector String)))] :returns Any (get l 0))")]
    [InlineData("(println (get [1 2] 0) (get \"ab\" 0) (get #{1} 1) (get {:a 1} :a) (get nil 0))")]
    [InlineData("(println (get (new System.Collections.Generic.SortedDictionary<String,Int32>) \"a\"))")]
    public void Get_of_what_may_have_keys_is_not_reported(string source) => Assert.Empty(Errors(source));

    private const string Aliases = """
        (import [System.Array :as Arrays])
        (import [System.Collections.Generic.List<string> :as Names])

        """;

    // Each needs the alias to find the member that takes the delegate.
    [Theory]
    [InlineData(Aliases + "(Arrays:Exists<string> (Arrays:Empty<string>) (fn [x] (+ x 1)))")]
    [InlineData(Aliases + "(def names (new Names))\n(.ForEach names (fn [x] (+ x 1)))")]
    [InlineData(Aliases + "(.ForEach (new Names) (fn [x] (+ x 1)))")]
    public void A_member_is_found_through_an_import_alias(string source) => Assert.Single(Errors(source));

    [Theory]
    [InlineData("(def d (new System.Collections.Generic.Dictionary<string,int>))\n(put! d \"a\" \"x\")", "value", "Integer")]
    [InlineData("(def d (new System.Collections.Generic.Dictionary<string,int>))\n(put! d 5 1)", "key", "String")]
    public void Put_says_what_a_dotnet_dictionary_holds(string source, string parameter, string type)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("The put! function expects", shown);
        Assert.Contains(type, shown);
        Assert.DoesNotContain(".Item", shown);
        Assert.Contains(parameter, error.Message);
    }
}
