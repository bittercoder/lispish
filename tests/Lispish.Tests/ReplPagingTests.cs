using Lispish;

namespace Lispish.Tests;

public class ReplPagingTests
{
    private const string Setup = "(define (from n) (lazy-seq (cons n (from (+ n 1)))))\n";

    private static string Run(string input)
    {
        var output = new StringWriter { NewLine = "\n" };
        Repl.Run(new StringReader(input), output);
        return output.ToString();
    }

    private static string Numbers(int first, int last) => string.Join(" ", Enumerable.Range(first, last - first + 1));

    private static string Quoted(int count) => $"'({Numbers(1, count)})\n";

    private static string More(int shown) => $"; {shown} shown, more to come. Type (more) for the next page.\n";

    [Fact]
    public void ADisplayableValueIsPrintedAsItsPlainText() =>
        Assert.Contains("graph TD; A-->B\n", Run("(show-mermaid \"graph TD; A-->B\")\n"));

    [Fact]
    public void ADisplayEndsWhatMoreWouldContinue() =>
        Assert.Contains("Nothing more to show.", Run(Quoted(120) + "(show-mermaid \"a\")\n(more)\n"));

    [Fact]
    public void FiftyItemsAreShownWhole() => Assert.Contains($"({Numbers(1, 50)})\n", Run(Quoted(50)));

    [Fact]
    public void ALongerListIsShownAPageAtATime()
    {
        var output = Run(Quoted(120) + "(more)\n(more)\n(more)\n");
        Assert.Contains($"({Numbers(1, 50)}\n{More(50)}", output);
        Assert.Contains($" {Numbers(51, 100)}\n{More(100)}", output);
        Assert.Contains($" {Numbers(101, 120)})\n", output);
        Assert.Contains("Nothing more to show.\n", output);
    }

    [Fact]
    public void EndlessSequencesCanBePaged()
    {
        var output = Run(Setup + "(from 1)\n(more)\n");
        Assert.Contains($"({Numbers(1, 50)}\n{More(50)}", output);
        Assert.Contains($" {Numbers(51, 100)}\n{More(100)}", output);
    }

    [Fact]
    public void OtherInputKeepsThePlace() => Assert.Contains(
        $" {Numbers(51, 60)})\n", Run(Quoted(60) + "(+ 1 2)\n(more)\n"));

    [Fact]
    public void DescriptionsArePagedOnePerLine()
    {
        var output = Run("(types System)\n(more)\n");
        Assert.Contains("(#<class System.", output);
        Assert.Contains(">\n" + More(50), output);
        Assert.Contains(">\n" + More(100), output);
    }

    [Fact]
    public void AnErrorWhileFetchingAPageIsReported()
    {
        var output = Run("(define (f n) (lazy-seq (if (= n 60) (/ 1 0) (cons n (f (+ n 1))))))\n(f 1)\n(more)\n(more)\n");
        Assert.Contains("error: Division by zero", output);
        Assert.Contains("Nothing more to show.", output);
    }
}
