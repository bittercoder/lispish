using Lispish;

namespace Lispish.Tests;

public class SequencePrintingTests
{
    private const string Definitions = """
        (define (numbers-from n) (lazy-seq (cons n (numbers-from (+ n 1)))))
        (define (up-to n m) (lazy-seq (if (> n m) nil (cons n (up-to (+ n 1) m)))))
        (define (deeper) (lazy-seq (list (deeper))))
        """;

    private static string Eval(string expression)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var e in Parser.ParseAll(Definitions + expression)) result = evaluator.Eval(e);
        return result.ToSyntax();
    }

    private static string Numbers(int first, int last) => string.Join(' ', Enumerable.Range(first, last - first + 1));

    [Fact]
    public void AnEndlessSequence_ShowsItsFirstHundredItems() =>
        Assert.Equal($"({Numbers(0, 99)} ...)", Eval("(numbers-from 0)"));

    [Fact]
    public void ASequenceOfExactlyTheLimit_IsShownInFull() =>
        Assert.Equal($"({Numbers(1, 100)})", Eval("(up-to 1 100)"));

    [Fact]
    public void ALongerSequence_IsCutShort() => Assert.Equal($"({Numbers(1, 100)} ...)", Eval("(up-to 1 101)"));

    [Fact]
    public void ItemsConsedInFrontCountTowardsTheLimit() =>
        Assert.Equal($"(-1 {Numbers(0, 98)} ...)", Eval("(cons -1 (numbers-from 0))"));

    [Fact]
    public void OrdinaryListsAreNeverCutShort()
    {
        var text = $"({Numbers(1, 500)})";
        Assert.Equal(text, Eval("'" + text));
    }

    [Fact]
    public void EndlessNesting_IsCutShort()
    {
        var text = Eval("(deeper)");
        Assert.Equal(new string('(', 10) + "..." + new string(')', 10), text);
    }

    [Fact]
    public void AnEndlessSequenceInsideAList_IsCutShort() =>
        Assert.Equal($"(({Numbers(0, 99)} ...))", Eval("(list (numbers-from 0))"));
}
