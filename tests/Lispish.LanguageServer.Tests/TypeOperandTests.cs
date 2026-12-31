namespace Lispish.LanguageServer.Tests;

public class TypeOperandTests
{
    private const string Uri = "file:///operands.lsp";

    [Theory]
    [InlineData("(matches? (one-of :a :b) :a)")]
    [InlineData("(fits? (one-of :a) Keyword)")]
    [InlineData("(explain (suggest :a) 1)")]
    [InlineData("(values-of (one-of :x :y))")]
    [InlineData("(cast object \"a\")")]
    public void NothingInATypeIsAnUndefinedName(string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, code);

        var problems = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (int)d!["severity"]! <= 2)
            .Select(d => (string)d!["message"]!);

        Assert.Empty(problems);
    }
}
