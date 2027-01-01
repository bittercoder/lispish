using System.Text.Json.Nodes;
using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>The code action that writes <c>:returns</c> where the result can be told.</summary>
public sealed class AddReturnsActionTests
{
    private static string? Applied(string marked)
    {
        var cursor = marked.IndexOf('|');
        var text = marked.Remove(cursor, 1);
        var actions = CodeActions.For("file:///a.lsp", text, cursor, cursor, [], new Evaluator().Forms, []);
        var action = actions.FirstOrDefault(a => ((string)a!["title"]!).StartsWith("Add :returns", StringComparison.Ordinal));
        if (action is null) return null;
        var edit = (JsonObject)action["edit"]!["changes"]!["file:///a.lsp"]![0]!;
        var index = new TextIndex(text);
        var at = index.Offset((int)edit["range"]!["start"]!["line"]!, (int)edit["range"]!["start"]!["character"]!);
        return text.Insert(at, (string)edit["newText"]!);
    }

    [Theory]
    [InlineData("(defn f| [x] \"a\")", "(defn f [x] :returns String \"a\")")]
    [InlineData("(defn f [x]\n  (println x)\n  1|)", "(defn f [x] :returns Integer\n  (println x)\n  1)")]
    [InlineData("(defn g [] :returns (List String) [])\n(defn f| [] (g))", "(defn g [] :returns (List String) [])\n(defn f [] :returns (List String) (g))")]
    public void Writes_the_result_that_can_be_told(string source, string expected) => Assert.Equal(expected, Applied(source));

    [Theory]
    [InlineData("(defn f| [x] :returns String \"a\")")]
    [InlineData("(defn f| [x] x)")]
    [InlineData("(defn f| [x] nil)")]
    [InlineData("(defn f| [x] (g x))")]
    [InlineData("(defn f [x] 1)\n(f 1)|")]
    [InlineData("(defn g [] :returns String \"a\")\n(defn f| [g] (g))")]
    public void Is_not_offered_otherwise(string source) => Assert.Null(Applied(source));
}
