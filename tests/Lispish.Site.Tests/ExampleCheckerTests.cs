namespace Lispish.Site.Tests;

public class ExampleCheckerTests
{
    // The example is taken to start on line 10 of its page.
    private static Task<IReadOnlyList<string>> Check(params string[] lines) =>
        ExampleChecker.Check(new Example(10, string.Join('\n', lines)), TimeSpan.FromSeconds(30));

    private static async Task Passes(params string[] lines) => Assert.Empty(await Check(lines));

    private static async Task Fails(string expected, params string[] lines) =>
        Assert.Contains(expected, Assert.Single(await Check(lines)));

    [Fact]
    public Task AValue_MayBeExpectedAfterItsExpression_OrBelowIt() => Passes(
        "(define x 2) ; a note",
        "(+ x 1) ;=> 3",
        "(list x",
        "      x)",
        ";=> (2 2)",
        "\"a;=> b\"");

    [Fact]
    public Task AWrongValue_IsReportedWithItsLine() => Fails("line 11: expected ;=> 4, got 3", "(define x 2)", "(+ x 1) ;=> 4");

    [Fact]
    public Task AnErrorThatWasNotExpected_Fails() => Fails("line 10: error: Unbound symbol", "(nope)");

    [Fact]
    public Task AnExpectedError_IsMatchedByPartOfIt() => Passes("(nope) ;error> Unbound symbol: nope");

    [Fact]
    public Task AnExpectedErrorThatDoesNotHappen_Fails() => Fails("expected ;error> boom", "1 ;error> boom");

    [Fact]
    public Task CodeAfterAnError_IsNeverRun_AndSoFails() => Fails("never run", "(nope) ;error> nope", "(+ 1 2)");

    [Fact]
    public Task AParseError_Fails() => Fails("Parse error", "(+ 1");

    [Fact]
    public Task PrintedLines_AreExpectedInOrder() => Passes(
        "(System.Console:WriteLine \"a\")",
        "(System.Console:WriteLine \"  b\")",
        ";out> a",
        ";out>   b",
        ";=> nil");

    [Fact]
    public Task OtherPrintedOutput_Fails() =>
        Fails("printed", "(System.Console:WriteLine \"a\")", ";out> b");

    [Fact]
    public Task PrintedOutput_NeedNotBeExpected() => Passes("(System.Console:WriteLine \"a\")");

    [Fact]
    public Task ALongSequence_IsExpectedByItsFirstPage() => Passes(
        "(define (from n) (lazy-seq (cons n (from (+ n 1)))))",
        "(take 2 (from 0)) ;=> (0 1)");

    [Theory]
    [InlineData("1 ; => 1")]
    [InlineData("1 ;;=> 1")]
    [InlineData("1 ;out>")]
    [InlineData("1 ;error>")]
    public Task AnExpectationThatIsMisspelt_OrEmpty_Fails(string line) => Fails("line 10", line);

    [Fact]
    public Task AMermaidDiagram_IsExpectedByItsSource() => Passes(
        "(show-mermaid \"graph TD; A-->B\")",
        ";mermaid> graph TD; A-->B",
        ";=> graph TD; A-->B");

    [Fact]
    public Task AnyMediaType_MayBeExpected() => Passes(
        "(display \"text/html\" \"<b>x</b>\")",
        ";as text/html> <b>x</b>");

    [Fact]
    public Task AWrongMermaidSource_Fails() => Fails("expected ;mermaid> graph LR; A-->B, got graph TD; A-->B",
        "(show-mermaid \"graph TD; A-->B\") ;mermaid> graph LR; A-->B");

    [Fact]
    public Task AMediaTypeThatWasNotShown_Fails() =>
        Fails("expected ;as text/html> x, got no text/html", "(show-mermaid \"g\") ;as text/html> x");

    [Fact]
    public Task AMediaTypeExpectedOfAValueThatIsNotRich_Fails() =>
        Fails("got no text/vnd.mermaid", "1 ;mermaid> g");

    [Theory]
    [InlineData("1 ;mermaid>")]
    [InlineData("1 ;as text/html")]
    [InlineData("1 ;as text/html>")]
    [InlineData("1 ;; mermaid> g")]
    public Task AMediaTypeExpectationThatIsMisspelt_OrEmpty_Fails(string line) => Fails("line 10", line);

    [Fact]
    public Task AnExpectationInsideAnExpression_Fails() => Fails("inside an expression", "(list 1 ;=> 1", " 2)");

    [Fact]
    public Task AnExpectationWithNoValue_Fails() => Fails("no value", ";=> 1");

    [Fact]
    public async Task AnExampleThatDoesNotEnd_Fails() => Assert.Contains("did not finish", Assert.Single(
        await ExampleChecker.Check(new Example(1, "(await (System.Threading.Tasks.Task:Delay 5000))"),
            TimeSpan.FromMilliseconds(100))));
}
