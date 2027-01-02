using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What ch/split is known to give.</summary>
public sealed class TypeSplitTests
{
    private const string Wanted = """
        (language :types :strict)
        (defn whole [(n :type Integer)] :returns Integer n)
        (defn evens? [(x :type Integer)] :returns Keyword (if (even? x) :even :odd))

        """;

    private const string Split = "(def ports (ch/split evens? :ports [:even :odd] (to-chan (list 1 2)))) ";

    private static List<string> Found(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Wanted + code)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    [Theory]
    [InlineData(Split + "(defn-async f [] :returns Any (<! (get ports :even)))")]
    [InlineData(Split + "(defn-async f [] :returns Any (<! (:odd ports)))")]
    [InlineData(Split + "(defn f [] :returns Any (ch/into [] (get ports :even)))")]
    [InlineData(Split + "(defn f [] :returns (Map Keyword Chan) ports)")]
    [InlineData("(defn f [(names :type (Vector Keyword))] :returns (Map Keyword Chan) (ch/split evens? :ports names (chan)))")]
    [InlineData("(defn f [] :returns Any (ch/into [] (get (ch/split evens? :ports '(:even :odd) (chan)) :even)))")]
    [InlineData("(defn f [] :returns Any (ch/into [] (get (ch/split evens? :ports (list :even :odd) (chan)) :even)))")]
    [InlineData("(defn f [] :returns Any (ch/into [] (get (ch/split evens? :ports (vector :even :odd) (chan)) :odd)))")]
    public void The_channels_of_a_split_are_known(string code) => Assert.Empty(Found(code));

    [Theory]
    [InlineData(Split + "(defn f [] :returns Any (close! (get ports :evens)))")]
    [InlineData(Split + "(defn f [] :returns Integer (whole (get ports :even)))")]
    [InlineData("(defn f [(names :type (Vector Keyword))] :returns Integer (whole (get (ch/split evens? :ports names (chan)) :even)))")]
    public void A_wrong_use_of_a_split_is_reported(string code) => Assert.NotEmpty(Found(code));
}
