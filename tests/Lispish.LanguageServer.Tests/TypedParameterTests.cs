namespace Lispish.LanguageServer.Tests;

public class TypedParameterTests
{
    private static string[] Codes(string text) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///main.lsp", text).Select(f => f.Code!)];

    [Theory]
    [InlineData("(defrecord P [x])\n(defn f [(a :type P) ({:keys [b]} :type Map) &key (s \",\" \"sep\" :type String)] (str a b s))")]
    [InlineData("(def (port :type Int32) 1)\n(println port)")]
    [InlineData("(defmacro m [(x :type Symbol)] `(quote ~x))\n(println (m a))")]
    [InlineData("(defn f [(x :type (where Integer (fn [y] (> y 0)) \"positive\"))] x)\n(f 1)")]
    [InlineData("(defn f [&optional (x :type Integer)] x)\n(f)")]
    public void Nothing_is_said_of_sound_typed_code(string source) => Assert.Empty(Codes(source));

    [Fact]
    public void A_wrong_keyword_is_still_found_on_a_typed_function() =>
        Assert.Contains("wrong-keyword", Codes("(defn f [&key (s \",\" \"sep\" :type String)] s)\n(f :t \"a\")"));

    [Fact]
    public void The_count_of_arguments_is_still_checked() =>
        Assert.Contains("wrong-arity", Codes("(defn f [(x :type String)] x)\n(f \"a\" \"b\")"));
}
