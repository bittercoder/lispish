using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class TypeNameCheckTests
{
    [Theory]
    [InlineData("(require lispish.results :refer (Result Ok))\n(defn f [(x :type Result)] x)")]
    [InlineData("(require lispish.results :refer (Result))\n(defn f [(x :type (Result Integer))] x)")]
    [InlineData("(require lispish.results :as r)\n(defn f [(x :type (r/Option Integer))] x)")]
    [InlineData("(defunion Tree<A> (leaf) (node (left :type (Tree A))))\n(defn f [(x :type (Tree Int32))] x)")]
    public void AUnionsNameIsKnownToCheck(string source)
    {
        var folder = Directory.CreateTempSubdirectory("typenames").FullName;
        try
        {
            var path = Path.Combine(folder, "main.lsp");
            File.WriteAllText(path, source);
            var server = Server.ForCheck(() => new Evaluator());
            Assert.Empty(server.Check(path).Findings);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
