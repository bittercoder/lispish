namespace Lispish.Tests;

// Faults found in review of async and await.
public partial class AsyncTests
{
    private const string Resource = """
        (define log (new System.Collections.Generic.List<System.String>))
        (define (make n) (new Lispish.Tests.AsyncDisposed log n))
        (define (note x) (.Add log x))

        """;

    [Theory]
    [InlineData("async-lambda", "(x)")]
    [InlineData("define-async", "(f x)")]
    public void AsyncForms_AreLaidOutWithTheirParametersOnTheFirstLine(string head, string parameters)
    {
        var output = new StringWriter();
        Repl.Run(new StringReader($"(macroexpand '(do ({head} {parameters} {new string('a', 90)})))\n"), output);

        Assert.Contains($"({head} {parameters}\n", output.ToString());
    }
}
