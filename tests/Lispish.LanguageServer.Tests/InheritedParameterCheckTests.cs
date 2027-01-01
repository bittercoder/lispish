using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

public class InheritedParameterCheckTests
{
    private const string Interface = "(definterface IShape (Area [this (scale Int32)] Double))\n";

    [Theory]
    [InlineData("(Area [this (scale String)] 1.0)")]
    [InlineData("(Area [this (scale Double)] 1.0)")]
    public void AParameterOfAnotherTypeThanTheInterfaceGivesIsReported(string method) => Assert.Equal(
        "IShape.Area takes System.Int32 here",
        Assert.Single(Messages(Interface + $"(defclass Square (:implements IShape {method}))")));

    [Theory]
    [InlineData("(Area [this (scale Int32)] 1.0)")]
    [InlineData("(Area [this (scale int)] 1.0)")]
    [InlineData("(Area [this scale] 1.0)")]
    public void AParameterThatMatchesIsNotReported(string method) =>
        Assert.Empty(Messages(Interface + $"(defclass Square (:implements IShape {method}))"));

    [Fact]
    public void AWrongArgumentOfABuiltInDoesNotAdviseChangingItsDeclaredType()
    {
        var finding = Assert.Single(Findings("(+ 1 \"a\")"));

        Assert.DoesNotContain("declared type", finding.Hint);
    }

    private static IReadOnlyList<string> Messages(string source) => Findings(source).Select(f => f.Message).ToList();

    private static IReadOnlyList<Finding> Findings(string source)
    {
        var folder = Directory.CreateTempSubdirectory("inherited").FullName;
        try
        {
            var path = Path.Combine(folder, "main.lsp");
            File.WriteAllText(path, source);
            return Server.ForCheck(() => new Evaluator()).Check(path).Findings.ToList();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
