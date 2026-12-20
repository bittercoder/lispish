using Lispish;

namespace Lispish.Tests;

// Evaluators on several threads share what is kept of types and methods, and must each get what they would alone.
public class DotNetCacheThreadTests
{
    private const string Program = """
        (define (sizes) (list (.Length (System.BitConverter:GetBytes 1))
                              (.Length (System.BitConverter:GetBytes true))
                              (.Length (System.BitConverter:GetBytes (cast System.Int16 1)))
                              (.Length (System.BitConverter:GetBytes 2.5))
                              (System.Numerics.BitOperations:LeadingZeroCount 8589934592)
                              (System.Numerics.BitOperations:LeadingZeroCount 1)))
        (define (dates) (.ToString (+ (System.DateTime:Parse "2020-01-01") (System.TimeSpan:FromDays 1)) "yyyy-MM-dd"))
        (define (collections) (.Count (new System.Collections.Generic.List<int> (list 1 2 3))))
        (list (sizes) (dates) (collections) System.String:Empty)
        """;

    private static string Run(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Fact]
    public void EvaluatorsOnManyThreadsGiveTheAnswerOfOne()
    {
        var expected = Run(Program);
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var start = new ManualResetEventSlim();
        var workers = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
        {
            start.Wait();
            for (var i = 0; i < 50; i++)
            {
                try
                {
                    var answer = Run(Program);
                    if (answer != expected) wrong.Add(answer);
                }
                catch (Exception e)
                {
                    wrong.Add(e.Message);
                }
            }
        })).ToList();
        // Another thread looks for types that are not there, which fills and then checks the misses.
        var seeker = new Thread(() =>
        {
            start.Wait();
            for (var i = 0; i < 200; i++)
                try { Run($"(new No.Such.Type{i % 7})"); }
                catch (EvalException) { }
        });
        workers.Add(seeker);
        workers.ForEach(t => t.Start());
        start.Set();
        workers.ForEach(t => t.Join());
        Assert.Empty(wrong);
    }
}
