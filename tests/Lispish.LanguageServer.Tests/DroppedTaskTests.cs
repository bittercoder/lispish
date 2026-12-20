using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>A call to a function defined with define-async, whose task is neither awaited nor kept, as CS4014 finds in C#.</summary>
public class DroppedTaskTests
{
    private const string Handle = "(define-async (handle x) (await (delay 1)) x)\n";

    private static List<JsonNode> Of(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open("file:///a.lsp", text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => d!).Where(d => (string?)d["code"] == "unawaited-task")];
    }

    [Theory]
    [InlineData("(define-async (run) (handle \"a\"))")]
    [InlineData("(define r (async-lambda () (handle \"a\")))")]
    [InlineData("(define-async (run) (handle \"a\") (await (handle \"b\")))")]
    public void ADroppedTaskIsAWarningOnTheCall(string body)
    {
        var found = Assert.Single(Of(Handle + body));
        Assert.Equal(2, (int?)found["severity"]);
        Assert.Contains("handle", (string?)found["message"]);
        Assert.Equal(1, (int?)found["range"]!["start"]!["line"]);
    }

    [Theory]
    [InlineData("(define-async (run) (await (handle \"a\")))")]
    [InlineData("(define-async (run) (define t (handle \"a\")) (await t))")]
    [InlineData("(define-async (run) (list (handle \"a\")))")]
    [InlineData("(define (run) (handle \"a\"))")]
    [InlineData("(define r (async-lambda (handle) (handle \"a\")))")]
    [InlineData("(define-async (run) (if true (await (handle \"a\")) nil))")]
    [InlineData("(define-async (run) (let (handle inc) (handle 1)))")]
    public void ATaskThatIsAwaitedKeptOrReturnedFromAFunctionIsNotFlagged(string body) => Assert.Empty(Of(Handle + body));

    [Fact]
    public void ARecursiveCallThatIsNotAwaitedIsFlagged() =>
        Assert.Single(Of("(define-async (again) (again))"));

    [Fact]
    public void AFunctionThatIsNotAsyncIsNotFlagged() =>
        Assert.Empty(Of("(define (f x) x)\n(define-async (run) (f 1))"));
}
