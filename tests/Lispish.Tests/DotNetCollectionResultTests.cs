using Lispish.LanguageServer;

namespace Lispish.Tests;

public static class CollectionResults
{
    public static List<string> Names() => ["a"];
    public static IList<int> Numbers() => [1];
    public static IReadOnlyList<string> ReadOnly() => ["a"];
    public static HashSet<string> Unique() => ["a"];
}

public class DotNetCollectionResultTests
{
    private const string Takes = "(defn f [(n :type Integer)] n)\n";
    private const string From = "Lispish.Tests.CollectionResults:";

    private static string[] Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(finding => finding.Severity == 1).Select(finding => finding.Message)];

    [Theory]
    [InlineData("(f (first (" + From + "Names)))")]
    [InlineData("(f (first (" + From + "ReadOnly)))")]
    [InlineData("(f (first (" + From + "Unique)))")]
    [InlineData("(.ToUpper (first (" + From + "Numbers)))")]
    [InlineData("(f (" + From + "Names))")]
    public void A_wrong_use_of_an_item_of_a_NET_collection_is_reported(string source) =>
        Assert.NotEmpty(Errors(Takes + source));

    [Theory]
    [InlineData("(def names (" + From + "Names))\n(count names)\n(map (fn [n] (.ToUpper n)) names)\n(.Add names \"b\")\n(.Count names)\n(.Sort names)\n(.get_Item names 0)")]
    [InlineData("(def names (" + From + "Names))\n(.Contains names \"b\")\n(doseq [n names] (.Length n))")]
    [InlineData("(def numbers (" + From + "Numbers))\n(count numbers)\n(reduce + 0 numbers)\n(.Add numbers 2)")]
    public void Using_a_NET_collection_as_what_it_is_is_not(string source) => Assert.Empty(Errors(Takes + source));
}
