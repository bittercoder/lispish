using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class SetPropertyCheckTests
{
    private const string Module = "(module shapes (export Box))\n(defclass Box (property Size int))";

    [Theory]
    [InlineData("(defn f [(b :type System.Text.StringBuilder)] (set! (.Length b) 3))")]
    [InlineData("(defn f [(b :type System.Text.StringBuilder) n] (set! (.Length b) n))")]
    [InlineData("(require \"shapes.lsp\" :as s)\n(def b (new s/Box 1))\n(set! (.Size b) 2)")]
    public void AValueThatThePropertyTakesIsNotReported(string source) => Assert.Empty(Messages(source));

    [Theory]
    [InlineData("(defn f [(b :type System.Text.StringBuilder)] (set! (.Length b) \"x\"))",
        "System.Text.StringBuilder.Length cannot be set to \"x\"")]
    [InlineData("(defn f [(v :type System.Version)] (set! (.Major v) 1))", "System.Version.Major can only be read")]
    [InlineData("(require \"shapes.lsp\" :as s)\n(def b (new s/Box 1))\n(set! (.Size b) \"big\")",
        "this is a String")]
    public void AValueThatThePropertyRefusesIsReported(string source, string expected) =>
        Assert.Contains(expected, Assert.Single(Messages(source)));

    private static IReadOnlyList<string> Messages(string source)
    {
        var folder = Directory.CreateTempSubdirectory("setproperty").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "shapes.lsp"), Module);
            var path = Path.Combine(folder, "main.lsp");
            File.WriteAllText(path, source);
            var server = Server.ForCheck(() => new Evaluator());
            server.Reach(path);
            return server.Check(path).Findings.Select(f => f.Message).ToList();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
