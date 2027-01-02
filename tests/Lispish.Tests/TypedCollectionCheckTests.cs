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

    private const string Extensions = "(import System.Collections.Generic)\n";
    private const string Shared = "(def shared (new System.Collections.Concurrent.ConcurrentDictionary<string,int>))\n";

    [Theory]
    [InlineData(Scores + "(.ContainsKey scores 1)")]
    [InlineData(Scores + "(.ContainsValue scores \"x\")")]
    [InlineData(Scores + "(.Remove scores :a)")]
    [InlineData(Scores + "(.TryGetValue scores 2)")]
    [InlineData(Made + "(.ContainsKey made 1)")]
    [InlineData(Declared + "(.ContainsKey d 1) nil)")]
    [InlineData(Extensions + Scores + "(.GetValueOrDefault scores 3)")]
    [InlineData(Extensions + Scores + "(.GetValueOrDefault scores \"a\" \"zero\")")]
    [InlineData(Shared + "(.GetOrAdd shared 1 2)")]
    [InlineData(Shared + "(.TryUpdate shared \"a\" 1 \"x\")")]
    [InlineData(Extensions + Made + "(.GetValueOrDefault made \"a\" nil)")]
    public void A_wrong_key_or_value_asked_about_is_reported(string source) => Assert.Single(Errors(source));

    [Theory]
    [InlineData(Scores + "(.ContainsKey scores \"a\")\n(.Remove scores \"a\")\n(.TryGetValue scores \"a\")")]
    [InlineData(Extensions + Scores + "(.GetValueOrDefault scores \"a\")\n(.GetValueOrDefault scores \"a\" 0)\n(.GetValueOrDefault scores \"a\" nil)")]
    [InlineData(Shared + "(.GetOrAdd shared \"a\" 1)\n(.GetOrAdd shared \"a\" (fn [k] 1))\n(.TryRemove shared \"a\")")]
    [InlineData("(def d (mutable-dict))\n(.ContainsKey d 1)\n(.Remove d :a)")]
    public void A_right_key_asked_about_is_not_reported(string source) => Assert.Empty(Errors(source));

    // .NET does not give an accessor as a member, so running the call says that there is none.
    [Theory]
    [InlineData(Made + "(.set_Item made 1 2)")]
    [InlineData(Made + "(.get_Item made 1)")]
    public void An_accessor_is_not_judged_as_a_member(string source) => Assert.Empty(Errors(source));

    // A set that is not an ISet<> is one too, both for a check and for a run.
    [Fact]
    public void Get_on_a_read_only_set_is_reported() => Assert.Single(Errors(
        "(defn f [(s :type System.Collections.Generic.IReadOnlySet<int>)] :returns nil (get s 1) nil)"));

    [Fact]
    public void Get_on_a_read_only_dictionary_is_not_reported() => Assert.Empty(Errors(
        "(defn f [(d :type System.Collections.Generic.IReadOnlyDictionary<string,int>)] :returns nil (get d \"a\") nil)"));

    [Theory]
    [InlineData("(.SetAt d 0 5 1)", "a key of type String")]
    [InlineData("(.SetAt d 0 \"a\" \"x\")", "a value of type Int32")]
    [InlineData("(.SetAt d 0 \"x\")", "a value of type Int32")]
    public void An_overload_is_judged_by_its_own_parameters(string call, string wanted)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(
            "(def d (new System.Collections.Generic.OrderedDictionary<string,int>))\n(put! d \"a\" 1)\n" + call));
        Assert.Contains(wanted, error.Message);
    }

    [Theory]
    [InlineData(Made + "(.Add made \"a\" \"x\")", "value", "Int32", "\"x\")")]
    [InlineData(Made + "(.Add made 1 2)", "key", "String", "1 2)")]
    [InlineData(Made + "(made.Add \"a\" \"x\")", "value", "Int32", "\"x\")")]
    [InlineData(Made + "(set! (.Item made \"a\") \"x\")", "value", "Int32", "\"x\")")]
    [InlineData(Made + "(set! (.Item made 1) 2)", "key", "String", "1) 2)")]
    [InlineData(Made + "(.ContainsKey made 1)", "key", "String", "1)")]
    [InlineData(Extensions + Made + "(.GetValueOrDefault made 1)", "key", "String", "1)")]
    [InlineData(Extensions + Made + "(.GetValueOrDefault made \"a\" \"x\")", "value", "Int32", "\"x\")")]
    [InlineData(Made + "(.Add (as System.Collections.Generic.IDictionary<string,int> made) \"a\" \"x\")", "value", "Int32", "\"x\")")]
    public void A_member_of_a_dotnet_dictionary_says_what_is_at_fault(string source, string part, string type, string at)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        Assert.Contains($"takes a {part} of type {type}", error.Message);
        var lines = DiagnosticRenderer.Render(error).Split('\n');
        var caret = Array.FindIndex(lines, l => l.Contains('^'));
        Assert.Equal(lines[caret - 1].IndexOf(at, StringComparison.Ordinal), lines[caret].IndexOf('^'));
    }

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

    // The receiver is made of a generic type by the name that an import gives it.
    [Theory]
    [InlineData("(import System.Collections.Generic.List :as Many)\n(.ForEach (new Many<string>) (fn [x] (+ x 1)))")]
    [InlineData("(import System.Collections.Generic.List)\n(.ForEach (new List<string>) (fn [x] (+ x 1)))")]
    public void A_member_is_found_through_an_imported_generic_type(string source) =>
        Assert.Contains("String", Assert.Single(Errors(source)).Message);

    [Theory]
    [InlineData("(def d (new System.Collections.Generic.Dictionary<string,int>))\n(put! d \"a\" \"x\")", "value", "Int32")]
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
