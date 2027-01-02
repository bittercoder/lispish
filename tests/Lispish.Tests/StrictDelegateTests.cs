using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode knows of a function that .NET takes as a delegate.</summary>
public sealed class StrictDelegateTests
{
    private const string Words = "System.Collections.Generic.List<System.String>";

    private const string Numbers = "System.Collections.Generic.List<System.Int32>";

    private const string Text = "(defn text [(s :type String)] :returns String s)\n";

    private static List<string> Errors(string body) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp",
                $"(language :types :strict)\n{Text}(defn f [(w :type {Words}) (n :type {Numbers}) (s :type String)] :returns Any\n  {body})")
            .Where(f => f.Severity == 1).Select(f => f.Whole?.Text ?? f.Message)
    ];

    [Theory]
    [InlineData("(.Find w (fn [x] (= (text x) \"a\")))")]
    [InlineData("(w.Find (fn [x] (= (text x) \"a\")))")]
    [InlineData("(.Sort n (fn [a b] (- a b)))")]
    [InlineData("(.ForEach n (fn [x] (inc x)))")]
    [InlineData("(.Where w (fn [x] (= (text x) \"a\")))")]
    [InlineData("(.Where s (fn [c] (= c \\a)))")]
    [InlineData("(.Select w (fn [x] (text x)))")]
    [InlineData("(.ConvertAll n (fn [x] (inc x)))")]
    [InlineData("(cast System.Func<System.Int32,System.Double> (fn [x] (inc x)))")]
    [InlineData("(cast System.Func<System.String,System.String> (fn [x] nil))")]
    [InlineData("(cast System.Action<System.String> (fn [x] (text x)))")]
    [InlineData("(.Where (list s) (fn [x] (= (text x) \"a\")))")]
    [InlineData("(.Sum [s] (fn [x] (count (text x))))")]
    [InlineData("(cast System.Func<System.String,System.Xml.Linq.XName> (fn [x] x))")]
    [InlineData("(cast System.Action<System.String,System.Int32> (fn [& args] (count args)))")]
    [InlineData("(cast System.Action<System.String,System.Int32> (fn [&optional a b] (text a)))")]
    public void Parameters_are_what_the_delegate_takes(string body) => Assert.Empty(Errors(body));

    [Theory]
    [InlineData("(.ForEach w (fn [x] (inc x)))", "inc")]
    [InlineData("(w.ForEach (fn [x] (inc x)))", "inc")]
    [InlineData("(.Sort w (fn [a b] (- (count a) (inc b))))", "inc")]
    [InlineData("(.Where s (fn [c] (= (inc c) 1)))", "inc")]
    [InlineData("(.ForEach n (fn [x] (text x)))", "text")]
    [InlineData("(cast System.Action<System.Int32> (fn [x] (text x)))", "text")]
    [InlineData("(as System.Action<System.Int32> (fn [x] (text x)))", "text")]
    [InlineData("(System.Array:ForEach (.ToArray w) (cast System.Action<System.Int32> text))", "cast")]
    [InlineData("(.ForEach n text)", ".ForEach")]
    [InlineData("(.ForEach n (fn [(x :type String)] x))", ".ForEach")]
    [InlineData("(.Where (list s) (fn [x] (= (inc x) 1)))", "inc")]
    [InlineData("(.Select [1 2] (fn [x] (text x)))", "text")]
    [InlineData("(cast System.Action<System.String,System.Int32> (fn [&optional a b] (text b)))", "text")]
    public void A_parameter_used_as_another_type_is_reported(string body, string by) =>
        Assert.StartsWith($"{by}:", Assert.Single(Errors(body)));

    [Theory]
    [InlineData("(.Find w (fn [x] (text x)))", ".Find: match must give Boolean")]
    [InlineData("(.Sort n (fn [a b] \"first\"))", ".Sort: comparison must give Integer")]
    [InlineData("(.Where w (fn [x] nil))", ".Where: predicate must give Boolean")]
    [InlineData("(cast System.Func<System.String,System.Int32> (fn [x] (text x)))", "cast: value must give Integer")]
    [InlineData("(.First (list s) (fn [x] (text x)))", ".First: predicate must give Boolean")]
    public void A_result_the_delegate_cannot_take_is_reported(string body, string message) =>
        Assert.StartsWith(message, Assert.Single(Errors(body)));

    // Sum is overloaded on what the function gives, and a generic method's own type is not fixed by the receiver.
    [Theory]
    [InlineData("(.Sum n (fn [x] (inc x)))")]
    [InlineData("(.Sum n (fn [x] \"one\"))")]
    [InlineData("(.ConvertAll n (fn [x] \"one\"))")]
    public void What_overloads_disagree_on_is_left_unknown(string body) => Assert.Empty(Errors(body));

    [Theory]
    [InlineData("(do (def v w) (set! v n) (v.ForEach (fn [x] (inc x))))")]
    [InlineData("(do (import Acme.Unknown) (.Where w (fn [x] (= (inc x) 1))))")]
    public void A_parameter_stays_unknown_where_the_method_is_not_known(string body) =>
        Assert.Contains("unknown", Assert.Single(Errors(body)));

    [Fact]
    public void A_named_function_is_judged_where_overloads_differ_in_size() =>
        Assert.StartsWith(".Where: text takes a String", Errors("(.Where n text)")[0]);

    [Fact]
    public void A_parameter_stays_unknown_where_the_function_fits_delegates_of_two_sizes() =>
        Assert.Contains("unknown", Assert.Single(Errors(
            "(.Where w (fn [x &optional i] (text x)))")));
}
