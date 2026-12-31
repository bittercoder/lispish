namespace Lispish.Tests;

/// <summary>Completion and signature help inside (:meta ...), with the code closed and open.</summary>
public sealed class MetadataHelpTests
{
    private const string Route =
        "(defmeta route \"Serves.\" [(method :type (one-of :get :post)) (path :type String)] :on #{:function})\n"
        + "(defmeta shape [] :on #{:record})\n";

    private static List<string> Complete(string source)
    {
        using var evaluator = new Evaluator();
        var text = Route + source;
        return [.. new Completer(evaluator).Complete(text.Replace("|", ""), text.IndexOf('|')).Items];
    }

    [Theory]
    [InlineData("(defn f (:meta (|)) [] 1)")]
    [InlineData("(defn f (:meta (|")]
    public void The_keys_that_fit_are_completed(string source)
    {
        var found = Complete(source);

        Assert.Equal(["deprecated", "doc", "private", "route", "since"], found);
    }

    [Theory]
    [InlineData("(defn f (:meta (route :|)) [] 1)")]
    [InlineData("(defn f (:meta (route :|")]
    public void The_values_of_a_key_are_completed(string source)
    {
        var found = Complete(source);

        Assert.Contains(":get", found);
        Assert.Contains(":post", found);
    }

    [Theory]
    [InlineData("(defn f (:meta (route |)) [] 1)")]
    [InlineData("(defn f (:meta (route |")]
    public void A_key_has_signature_help(string source)
    {
        using var evaluator = new Evaluator();
        var text = Route + source;

        var line = new SignatureHelper(evaluator).At(text.Replace("|", ""), text.IndexOf('|'));

        Assert.Equal("(route method (path :type String))", line?.Label);
    }
}
