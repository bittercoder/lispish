namespace Lispish.Tests;

/// <summary>
/// <c>.Name</c> and <c>Type:Member</c> keep what they look up, so these change what a name means between two reads of
/// it.
/// </summary>
public class DotNetMemberCacheTests
{
    private static SExprBase Run(Evaluator evaluator, string source) => evaluator.EvalAll(source);

    private const string Extensions = "(import Lispish.Tests.Extensions)";

    [Theory]
    [InlineData("(define (f) (.Shout \"a\")) (try (f) (catch System.Exception e nil)) " + Extensions + " (f)", "\"A!\"")]
    [InlineData("(import System.Text) (define (f) (import Lispish.Tests.Extensions) (.Shout \"a\")) (f) (f)", "\"A!\"")]
    [InlineData("(import System.Int32 :as T) (define (f) T:MaxValue) (f) (import System.Byte :as T) (f)", "255b")]
    [InlineData("(import System.Int32 :as T) (define (f) (import System.Byte :as T) T:MaxValue) "
        + "(list T:MaxValue (f) T:MaxValue)", "(2147483647 255b 2147483647)")]
    [InlineData("(define (f) Lispish.Tests.MutableStatics:Field) (define a (f)) "
        + "(set! Lispish.Tests.MutableStatics:Field \"two\") (list a (f))", "(\"one\" \"two\")")]
    [InlineData("(define (f) Lispish.Tests.MutableStatics:Property) (define a (f)) "
        + "(set! Lispish.Tests.MutableStatics:Property 2) (list a (f))", "(1 2)")]
    public void AChangeIsSeenByTheNextRead(string source, string expected)
    {
        MutableStatics.Field = "one";
        MutableStatics.Property = 1;
        using var evaluator = new Evaluator();
        Assert.Equal(expected, Run(evaluator, source).ToSyntax());
    }

    [Fact]
    public void OneEvaluatorsImportsAreNotAnothers()
    {
        using var importing = new Evaluator();
        using var other = new Evaluator();
        Assert.Equal("\"A!\"", Run(importing, Extensions + " (.Shout \"a\")").ToSyntax());

        var error = Assert.Throws<EvalException>(() => Run(other, "(.Shout \"a\")"));
        Assert.Equal("System.String has no public instance member named Shout", error.Detail);
    }

    [Theory]
    [InlineData("", ".Length")]
    [InlineData(Extensions, ".Shout")]
    [InlineData("", "System.Math:Abs")]
    [InlineData("", "System.String:Join")]
    public void NamingAMemberAgainAllocatesNothing(string setup, string name)
    {
        using var evaluator = new Evaluator();
        if (setup.Length > 0) Run(evaluator, setup);

        Assert.Equal(Allocated(evaluator, "1"), Allocated(evaluator, name));
    }

    // The least of several measurements, as ParserAllocationTests takes.
    private static long Allocated(Evaluator evaluator, string code)
    {
        var expression = Parser.ParseAll(code)[0];
        for (var i = 0; i < 100; i++) evaluator.Eval(expression);

        var least = long.MaxValue;
        for (var i = 0; i < 20; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            evaluator.Eval(expression);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }
}

public static class MutableStatics
{
    public static string Field = "one";
    public static int Property { get; set; } = 1;
}
