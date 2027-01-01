using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class DistinctTypeCheckTests
{
    private const string Lengths = "(deftype Meters :distinct Double)\n(deftype Feet :distinct Double)\n";

    private static IEnumerable<string> Check(string source, params (string Name, string Text)[] files)
    {
        var folder = Directory.CreateTempSubdirectory("distinct").FullName;
        try
        {
            foreach (var (name, text) in files) File.WriteAllText(Path.Combine(folder, name), text);
            var path = Path.Combine(folder, "main.lsp");
            File.WriteAllText(path, source);
            var server = Server.ForCheck(() => new Evaluator());
            server.Reach(path);
            return [.. server.Check(path).Findings.Select(f => f.Message)];
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("(defn f [(x :type Feet)] x)\n(f (Meters 1.0))")]
    [InlineData("(defn f [(x :type Meters)] x)\n(f 1.0)")]
    [InlineData("(Meters \"far\")")]
    [InlineData("(def d (Meters 1.0))\n(defn f [(x :type Double)] x)\n(f d)")]
    [InlineData("(Meters 1.0 2.0)")]
    public void AMixIsFoundBeforeRunning(string source) => Assert.Single(Check(Lengths + source));

    [Theory]
    [InlineData("(defn f [(x :type Meters)] (:value x))\n(println (f (Meters 1.0)) (Meters? 1))")]
    public void RightUseIsNotReported(string source) => Assert.Empty(Check(Lengths + source));

    [Fact]
    public void RightUseIsNotReportedInAStrictFile() => Assert.Empty(Check("(language :types :strict)\n" + Lengths
        + "(defn f [(x :type Meters)] :returns Double (:value x))\n(println (f (Meters 1.0)))"));

    [Fact]
    public void ItIsKnownThroughRequire() => Assert.Single(Check(
        "(require \"units.lsp\" :refer (Meters Feet))\n(defn f [(x :type Feet)] x)\n(f (Meters 1.0))",
        ("units.lsp", "(module units (export Meters Meters? Feet Feet?))\n" + Lengths)));
}
