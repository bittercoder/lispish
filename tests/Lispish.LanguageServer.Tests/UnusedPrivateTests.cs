using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>
/// A module with no export list exports nothing (the evaluator links only the names that the list gives), so every
/// definition in it is private. A file that is not a module has all of its definitions global.
/// </summary>
public class UnusedPrivateTests
{
    private static List<string> Unused(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open("file:///a.lsp", text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (string?)d!["code"] == "unused").Select(d => (string)d!["message"]!)];
    }

    [Fact]
    public void EveryDefinitionOfAModuleWithNoExportListIsPrivate()
    {
        var found = Assert.Single(Unused("(module m)\n(define (helper) 1)\n(define (used) 2)\n(used)"));
        Assert.Contains("helper", found);
    }

    [Fact]
    public void AnEntryPointNamedMainIsNotHinted()
    {
        var found = Assert.Single(Unused("(module m)\n(define (main) 1)\n(define (helper) 2)"));
        Assert.Contains("helper", found);
    }

    [Fact]
    public void AnEmptyExportListIsTheSame()
    {
        Assert.Single(Unused("(module m (export))\n(define (helper) 1)"));
    }

    [Fact]
    public void AFileThatIsNotAModuleKeepsAllItsDefinitionsPublic()
    {
        Assert.Empty(Unused("(define (helper) 1)"));
    }

    [Fact]
    public void ARecordUsedOnlyThroughItsPredicateOrAnAccessorIsUsed()
    {
        const string module = "(module m)\n(defrecord pt (x y))\n";
        Assert.Empty(Unused(module + "(define (get r) (pt-x r))\n(get 1)"));
        Assert.Empty(Unused(module + "(define (is r) (pt? r))\n(is 1)"));
        Assert.Equal(["'pt' is defined but never used"], Unused(module));
    }

    [Fact]
    public void ATypeThatIsNotCalledByNameMayStillBeReachedFromDotNet()
    {
        Assert.Empty(Unused("(module m)\n(defclass K (static F () int 1))\n(define (g) (K:F))\n(g)"));
        Assert.Empty(Unused("(module m)\n(defclass Unused)"));
    }
}
