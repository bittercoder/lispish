using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class ProtocolTypeCheckTests
{
    private const string Show = """
        (defprotocol Show (show [x] :returns String))
        (extend int Show (show [x] "n"))
        (defn f [(s :type Show)] :returns String (show s))

        """;

    private static IEnumerable<string> Check(string source, params (string Name, string Text)[] files)
    {
        var folder = Directory.CreateTempSubdirectory("protocols").FullName;
        try
        {
            foreach (var (name, text) in files) File.WriteAllText(Path.Combine(folder, name), text);
            var path = Path.Combine(folder, "main.lsp");
            File.WriteAllText(path, source);
            var server = Server.ForCheck(() => new Evaluator());
            server.Reach(path);
            return [.. server.Check(path).Findings.Where(f => f.Severity <= 2).Select(f => f.Message)];
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("(println (f 1))")]
    [InlineData("(println (f \"a\"))")]
    [InlineData("(defrecord dot [])\n(println (f (dot)))")]
    public void WithoutStrictNothingIsSaid(string source) => Assert.Empty(Check(Show + source));

    [Theory]
    [InlineData("(println (f \"a\"))")]
    [InlineData("(defrecord dot [])\n(println (f (dot)))")]
    public void StrictSaysWhatDoesNotSatisfy(string source) =>
        Assert.Contains("methods of Show", Assert.Single(Check("(language :types :strict)\n" + Show + source)));

    [Fact]
    public void StrictTakesWhatDoes() => Assert.Empty(Check("(language :types :strict)\n" + Show + "(println (f 1))"));

    [Fact]
    public void TheLanguagesProtocolsAreNotJudged() =>
        Assert.Empty(Check("(language :types :strict)\n(defn f [(s :type seq)] :returns Integer (count s))\n(println (f \"abc\"))"));

    [Fact]
    public void WhatIsExtendedFurtherAwayCounts() => Assert.Empty(Check(
        "(language :types :strict)\n(require \"a.lsp\" :refer (Show))\n(defn f [(s :type Show)] :returns Integer 1)\n(println (f 1))",
        ("a.lsp", "(module a (export Show))\n(require \"b.lsp\" :refer (Show))"),
        ("b.lsp", "(module b (export Show show))\n(defprotocol Show (show [x]))\n(extend int Show (show [x] x))")));

    [Fact]
    public void AMethodOfTheWrongResultIsFound() => Assert.Contains("Integer", Assert.Single(Check(
        "(defprotocol Show (show [x] :returns String))\n(extend int Show (show [x] 1))")));

    [Fact]
    public void AProtocolIsReferred() => Assert.Empty(Check(
        "(require \"show.lsp\" :refer (Show show))\n(defn f [(s :type Show)] (show s))",
        ("show.lsp", "(module shows (export Show show))\n(defprotocol Show (show [x]))")));
}
