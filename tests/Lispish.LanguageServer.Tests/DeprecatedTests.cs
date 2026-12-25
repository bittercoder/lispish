using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>The warning for a use of a name that <c>deprecate</c> marks.</summary>
public class DeprecatedTests
{
    private const string Uri = "file:///a.lsp";

    private const string Old = "(define (twice x) (* 2 x))\n(define (old x) (if (> x 0) (old 0) x))\n"
        + "(deprecate old :since \"0.2\" :use twice)\n";

    private static List<JsonNode> Of(string text, string code = "deprecated")
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => d!).Where(d => (string?)d["code"] == code)];
    }

    [Fact]
    public void EachUseIsAWarningButNotTheDefinitionOrTheDeprecation()
    {
        var found = Of(Old + "(old 1)\n(define (f) (map old (list 1)))");

        Assert.Equal([3, 4], found.Select(d => (int)d["range"]!["start"]!["line"]!));
        Assert.Equal("'old' is deprecated since 0.2: use twice instead", (string?)found[0]["message"]);
        Assert.Equal(2, (int?)found[0]["severity"]);
        Assert.Equal(2, (int?)found[0]["tags"]![0]); // Deprecated
    }

    [Fact]
    public void ADeprecatedMacroIsReportedWhereItIsCalled() =>
        Assert.Single(Of("(defmacro old (x) `(+ 1 ,x))\n(deprecate old :since \"0.2\")\n(old 1)"));

    [Fact]
    public void ALocalOfTheSameNameIsNotTheDeprecatedOne() =>
        Assert.Empty(Of(Old + "(define (f old) (old 1))"));

    [Fact]
    public void ABuiltInThatTheFileDeprecatesIsReported() =>
        Assert.Single(Of("(deprecate first :since \"0.2\" :use car)\n(first (list 1))"));

    [Fact]
    public void ABuiltInThatTheLanguageDeprecatesIsReported()
    {
        Deprecation.PretendCore(new Deprecation("first", "0.2", new Symbol("car"), BuiltIn: true));
        try
        {
            var found = Assert.Single(Of("(first (list 1))"));
            Assert.Equal("'first' is deprecated since Lispish 0.2: use car instead", (string?)found["message"]);
        }
        finally
        {
            Deprecation.PretendCore(null);
        }
    }

    [Theory]
    [InlineData("(require shapes :as s)\n(s/area 3)", "'s/area' is deprecated since 1.4: use s/surface instead")]
    [InlineData("(require shapes :refer (area))\n(area 3)", "'area' is deprecated since 1.4: use surface instead")]
    public void WhatAModuleDeprecatesIsReportedWhereItIsImported(string user, string message)
    {
        using var ws = new TempWorkspace(
            ("shapes.lsp", "(module shapes (export area surface))\n(define (surface x) (* x x))\n(define (area x) (surface x))\n"
                + "(deprecate area :since \"1.4\" :use surface)"),
            ("user.lsp", user));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("user.lsp"), user);
        var found = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (string?)d!["code"] == "deprecated" && (int)d["range"]!["start"]!["line"]! == 1);

        Assert.Equal(message, (string?)Assert.Single(found)!["message"]);
    }

    [Fact]
    public void TheQuickFixWritesTheReplacement()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, Old + "(old 1)");
        client.Notification("textDocument/publishDiagnostics");
        var actions = client.Request("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject { ["start"] = TestClient.Position(3, 0), ["end"] = TestClient.Position(3, 5) },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() }
        })["result"]!.AsArray();

        var fix = Assert.Single(actions, a => (string?)a!["kind"] == "quickfix")!;
        Assert.Equal("twice", (string?)fix["edit"]!["changes"]![Uri]![0]!["newText"]);
    }

    private const string Shapes = "(module shapes (export area size surface))\n(define (surface x) (* x x))\n"
        + "(define (side x) x)\n(define (area x) (surface x))\n(define (size x) (side x))\n"
        + "(deprecate area :since \"1.4\" :use surface)\n(deprecate size :since \"1.4\" :use side)\n";

    // What the quick fixes of the deprecations in a file that uses shapes would write.
    private static List<string> Fixes(string shapes, string user)
    {
        using var ws = new TempWorkspace(("shapes.lsp", shapes), ("user.lsp", user));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("user.lsp"), user);
        client.Notification("textDocument/publishDiagnostics");
        var actions = client.Request("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(ws.UriOf("user.lsp")),
            ["range"] = new JsonObject { ["start"] = TestClient.Position(0, 0), ["end"] = TestClient.Position(9, 0) },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() }
        })["result"]!.AsArray();
        return [.. actions.Where(a => (string?)a!["kind"] == "quickfix" && a["diagnostics"] is { } of && (string?)of[0]!["code"] == "deprecated")
            .Select(a => (string)a!["edit"]!["changes"]![ws.UriOf("user.lsp")]![0]!["newText"]!)];
    }

    [Theory]
    [InlineData("(require shapes :as s)\n(s/area 3)", "s/surface")]
    [InlineData("(require shapes)\n(area 3)", "surface")]
    [InlineData("(require shapes :refer (area surface))\n(area 3)", "surface")]
    public void TheQuickFixWritesANameThatIsThere(string user, string written)
    {
        Assert.Equal(written, Assert.Single(Fixes(Shapes, user).Distinct()));
    }

    [Theory]
    // The replacement is not referred.
    [InlineData("(require shapes :refer (area))\n(area 3)")]
    // It is not exported.
    [InlineData("(require shapes :as s)\n(s/size 3)")]
    [InlineData("(require shapes :refer (size))\n(size 3)")]
    public void ThereIsNoQuickFixThatWouldWriteANameThatIsNot(string user) =>
        Assert.Empty(Fixes(Shapes, user));

    [Fact]
    public void AReplacementWrittenWithTheModulesAliasIsNotGivenASecondOne() =>
        Assert.Empty(Fixes("(module shapes (export area))\n(require other :as o)\n(define (area x) x)\n(deprecate area :since \"1.4\" :use o/surface)",
            "(require shapes :as s)\n(s/area 3)"));

    [Theory]
    [InlineData("(require nowhere)", 1)]
    [InlineData("(require beside-the-program)", 0)]
    public void AModuleIsLookedForWhereRunningLooks(string require, int warnings)
    {
        // Running also looks in the folder the program was started in.
        var file = Path.Combine(Directory.GetCurrentDirectory(), "beside-the-program.lsp");
        File.WriteAllText(file, "(module beside-the-program (export))");
        try
        {
            using var ws = new TempWorkspace(("user.lsp", require));
            using var client = new TestClient();
            client.Initialize(ws.RootUri, [ws.RootUri]);
            client.Open(ws.UriOf("user.lsp"), require);
            Assert.Equal(warnings, client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
                .Count(d => (string?)d!["code"] == "module"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void ItCanBeTurnedOff()
    {
        using var client = new TestClient();
        client.Initialize((JsonNode)new JsonObject
        {
            ["diagnostics"] = new JsonObject { ["severity"] = new JsonObject { ["deprecated"] = "off" } }
        });
        client.Open(Uri, Old + "(old 1)");
        Assert.DoesNotContain(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray(),
            d => (string?)d!["code"] == "deprecated");
    }
}
