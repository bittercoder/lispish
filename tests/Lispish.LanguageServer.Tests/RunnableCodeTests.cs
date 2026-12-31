namespace Lispish.LanguageServer.Tests;

public class RunnableCodeTests
{
    private const string Uri = "file:///operands.lsp";

    [Theory]
    [InlineData("(matches? (one-of :a :b) :a)")]
    [InlineData("(fits? (one-of :a) Keyword)")]
    [InlineData("(explain (suggest :a) 1)")]
    [InlineData("(values-of (one-of :x :y))")]
    [InlineData("(cast object \"a\")")]
    [InlineData("(defmacro constant [name value] `(def ~name ~value))\n(constant limit (:meta (since \"2.0\")) 10)")]
    public void WhatRunsHasNoProblem(string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, code);

        var problems = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (int)d!["severity"]! <= 2)
            .Select(d => (string)d!["message"]!);

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("(matches? strin \"a\")", "strin")]
    [InlineData("(values-of colr)", "colr")]
    public void AMisspeltTypeIsStillReported(string code, string name)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, code);

        var problems = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => (string)d!["message"]!);

        Assert.Contains(problems, message => message.Contains(name));
    }
}
