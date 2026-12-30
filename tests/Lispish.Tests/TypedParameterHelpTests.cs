namespace Lispish.Tests;

public class TypedParameterHelpTests
{
    private const string Defined = "(defrecord P [x])\n(defn f [(name :type String) &key (n 1 \"how many\" :type Integer)] name)\n";

    [Theory]
    [InlineData("(f |)")]
    [InlineData("(f |")]
    [InlineData("(f \"a\" :|")]
    public void The_signature_shows_types_with_the_code_closed_and_open(string call)
    {
        using var evaluator = new Evaluator();
        var cursor = Defined.Length + call.IndexOf('|');
        var text = Defined + call.Replace("|", "");

        var line = new SignatureHelper(evaluator).At(text, cursor);

        Assert.Equal("(f (name :type String) [:n 1 :type Integer])", line?.Label);
    }

    [Theory]
    [InlineData("(defn g [(value :type String)] (str va|))")]
    [InlineData("(defn g [(value :type String)] (str va|")]
    [InlineData("(defn g [&key (value \"a\" :type String)] (str va|")]
    [InlineData("(defn g [([value] :type Vector)] (str va|")]
    public void A_typed_parameter_is_completed_with_the_code_closed_and_open(string source)
    {
        using var evaluator = new Evaluator();

        var found = new Completer(evaluator).Complete(source.Replace("|", ""), source.IndexOf('|'));

        Assert.Contains("value", found.Items);
    }
}
