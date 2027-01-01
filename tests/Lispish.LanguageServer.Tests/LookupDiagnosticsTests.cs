using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class LookupDiagnosticsTests
{
    [Theory]
    [InlineData("(:a {:a 1})")]
    [InlineData("(defn f [m] (:a m \"none\"))\n(f {})")]
    [InlineData("({:a 1} :a)\n(#{1} 1)\n([1 2] 0)")]
    [InlineData("(def m {})\n(m :a)\n(map m (list :a))")]
    [InlineData("(defn f [books] (map :title books))\n(f (list))")]
    public void CallingAKeywordOrCollectionIsNotFlagged(string source)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open("file:///a.lsp", source);
        Assert.Empty(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray());
    }
}
