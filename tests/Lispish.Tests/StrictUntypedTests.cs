using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode once reported as unknown, or said nothing of, and now knows the type of.</summary>
public sealed class StrictUntypedTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn whole [(n :type Integer)] :returns Integer n)
        (defn text [(s :type String)] :returns String s)
        (defn number [] :returns Number 1.5)
        (defprotocol Show (show [x] :returns String))
        (defrecord Box [(v :type Integer)])
        (extend Box Show (show [b] "box"))
        (definterface Named (title [this] string))

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [] :returns nil (System.Console:WriteLine \"x\"))")]
    [InlineData("(defn f [] (System.GC:Collect))")]
    [InlineData("(defn f [(a :type (Array Int32))] :returns nil (System.Array:Sort a))")]
    public void A_void_dotnet_method_gives_nil(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(whole (System.GC:Collect))")]
    [InlineData("(defn f [] :returns Integer (System.Console:WriteLine \"x\"))")]
    [InlineData("(whole (show (Box 1)))")]
    [InlineData("(whole (reify (:implements System.IDisposable (Dispose [this] nil))))")]
    [InlineData("(whole (dosync-async 1))")]
    [InlineData("(defn-async f [] :returns Integer (dosync-async 1))")]
    [InlineData("(defn-async f [] :returns String (await (dosync-async 1)))")]
    [InlineData("(defn f [] :returns String (let [sum 0] (dotimes [i 3] (set! sum (+ sum i))) sum))")]
    [InlineData("(defn f [(k :type Boolean)] :returns Integer (whole (if k (number) nil)))")]
    public void A_wrong_value_is_reported(string source) =>
        Assert.Contains(Assert.Single(Found(source)).Code, new[] { "wrong-type", "may-be-nil" });

    [Theory]
    [InlineData("(text (show (Box 1)))")]
    [InlineData("(defn f [] :returns Named (reify (:implements Named (title [this] \"a\"))))")]
    [InlineData("(defn-async f [] :returns Integer (await (dosync-async 1)))")]
    [InlineData("(defn f [] :returns System.Threading.Tasks.Task<object> (dosync-async 1))")]
    [InlineData("(defn f [] :returns Integer (let [sum 0] (dotimes [i 3] (set! sum (+ sum i))) sum))")]
    [InlineData("(defn f [] :returns Integer (let [i 0] (while (< i 3) (set! i (+ i 1))) i))")]
    public void A_right_value_is_not_reported(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_name_set_to_something_unknown_stays_unknown() =>
        Assert.Equal("strict", Assert.Single(Found("(defn f [x] :returns Integer (let [v 0] (set! v x) v))")).Code);
}
