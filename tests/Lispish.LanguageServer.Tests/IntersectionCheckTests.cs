using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class IntersectionCheckTests
{
    private static IEnumerable<string> Check(string source)
    {
        var folder = Directory.CreateTempSubdirectory("and").FullName;
        try
        {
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
    [InlineData("(defn f [(x :type (and String Integer))] x)")]
    [InlineData("(defn f [(x :type (and {:a Integer} {:b String}))] x)\n(f {:a 1})")]
    [InlineData("(defn f [(x :type (and {:a Integer} {:b String}))] x)\n(f 1)")]
    public void WhatCannotFitIsFound(string source) => Assert.NotEmpty(Check(source));

    [Theory]
    [InlineData("(defprotocol Show (show [x]))\n(defprotocol Size (size [x]))\n(defn f [(x :type (and Show Size))] (size x))")]
    [InlineData("(defn f [(x :type (and System.IComparable System.IFormattable))] x)\n(println (f 1))")]
    [InlineData("(defn f [(x :type (and {:a Integer} {:b String}))] (:b x))\n(println (f {:a 1 :b \"b\"}))")]
    public void RightUseIsNotReported(string source) => Assert.Empty(Check(source));
}
