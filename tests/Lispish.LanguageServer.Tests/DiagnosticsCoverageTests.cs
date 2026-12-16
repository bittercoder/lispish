using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>Diagnostics inside forms that used to be skipped whole: case, class-like forms, import, require, .NET names, macros.</summary>
public class DiagnosticsCoverageTests
{
    private const string Uri = "file:///a.lsp";

    private static List<JsonNode> Of(string text, string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => d!).Where(d => (string?)d["code"] == code)];
    }

    private static string Messages(List<JsonNode> found) => string.Join(", ", found.Select(f => (string?)f["message"]));

    // ---- case

    [Fact]
    public void ACaseResultIsCheckedForUndefinedNames()
    {
        var found = Assert.Single(Of("(define (f x) (case x 1 (nope x) 2 :two :other))", "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
    }

    [Fact]
    public void ACaseDefaultAndTestedExpressionAreChecked()
    {
        Assert.Single(Of("(define (f x) (case (nope x) 1 :one 2))", "undefined-symbol"));
        Assert.Single(Of("(define (f x) (case x 1 :one (nope x)))", "undefined-symbol"));
    }

    [Fact]
    public void ACaseResultIsCheckedForArity()
    {
        Assert.Equal(2, Of("(define (g a b) a)\n(define (f x) (case x 1 (g 1) 2 (g 1 2) (g 1 2 3)))", "wrong-arity").Count);
    }

    [Theory]
    [InlineData("(define (f x) (case x 1 :one 2 :two :other))")]
    [InlineData("(define (f x) (case x (1 2 3) :small foo :symbol (bar baz) :either nil))")]
    [InlineData("(define (f x) (case x \"a\" 1 :kw 2 true 3 false 4 nil 5))")]
    [InlineData("(define (g a b) a)\n(define (f x) (case x (g 1) :quoted-list-is-data 2 (g 1 2)))")] // a constant list is data, not a call
    [InlineData("(define (f x) (case x 1))")]
    [InlineData("(define (f x) (case x))")]
    [InlineData("(define (f x) (let (y 2) (case x 1 y 2 (+ y 1))))")]
    public void ValidCaseFormsAreNotFlagged(string text)
    {
        Assert.Empty(Of(text, "undefined-symbol"));
        Assert.Empty(Of(text, "wrong-arity"));
    }
}
