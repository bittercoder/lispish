namespace Lispish.LanguageServer.Tests;

public class QualifiedTypeTests
{
    private const string Uri = "file:///qualified.lsp";

    [Theory]
    [InlineData("(defn f [] :returns (results/Result Integer) (results/Ok 1))")]
    [InlineData("(defn f [(o :type (results/Option Integer))] o)")]
    public void AGenericTypeOfAModuleIsAppliedByItsQualifiedName(string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(require lispish.results :as results)\n" + code);

        var problems = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (int)d!["severity"]! <= 2)
            .Select(d => (string)d!["message"]!);

        Assert.Empty(problems);
    }
}
