using Lispish;

namespace Lispish.Tests;

/// <summary>Where a keyword or collection being callable must not change what is meant by it.</summary>
public class LookupReviewTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private const string Concurrent =
        "(define c (new System.Collections.Concurrent.ConcurrentDictionary<string,object>))\n";

    [Theory]
    [InlineData("(.GetOrAdd c \"k\" {:x 1})", "{:x 1}")]
    [InlineData("(.GetOrAdd c \"k\" :x)", ":x")]
    [InlineData("(.GetOrAdd c \"k\" #{1})", "#{1}")]
    [InlineData("(.AddOrUpdate c \"k\" {:x 1} (lambda (k old) old))", "{:x 1}")]
    [InlineData("(.AddOrUpdate c \"k\" #(1) (lambda (k old) old))", "#(1)")]
    public void ALookupGivenWhereTheValueFitsIsStoredAsItIs(string call, string expected) =>
        Assert.Equal(expected, Eval(Concurrent + call));

    [Theory]
    [InlineData("(sort :a (list {:a 2} {:a 1}))")]
    [InlineData("(sort {:a 1} (list 2 1))")]
    [InlineData("(sort #{1} (list 2 1))")]
    public void SortDoesNotCompareWithALookup(string call)
    {
        var error = Assert.Throws<EvalException>(() => Eval(call));
        Assert.Contains("(lambda (a b) (< (:a a) (:a b)))", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void ALookupIsNotADotNetComparison() =>
        Assert.Throws<EvalException>(() => Eval(
            "(define xs (new (System.Collections.Generic.List<object>)))\n(.Add xs 2)\n(.Add xs 1)\n(.Sort xs {2 1})"));

    [Fact]
    public void AnAmbiguousDelegateSaysToCastALookup()
    {
        var error = Assert.Throws<EvalException>(() => Eval("(import System.Linq)\n(.Sum (list {:a 1}) :a)"));
        Assert.Contains("(cast System.Func<...> function)", error.Message);
    }

    [Fact]
    public void ACastSaysWhichDelegateALookupIs() => Assert.Equal(
        "1", Eval("(import System.Linq)\n(.Sum (list {:a 1}) (cast System.Func<object,long> :a))"));

    [Theory]
    [InlineData("{1 2}")]
    [InlineData("#{1}")]
    [InlineData("#(1)")]
    public void ALookupIsNotAWayToCombine(string combine)
    {
        var error = Assert.Throws<EvalException>(() => Eval(
            "(require lispish.frames :as f)\n(define s (f/columns :day #(\"mon\") :fruit #(\"apple\") :units #(1)))\n"
            + $"(f/pivot-wider s :names-from :fruit :values-from :units :combine {combine})"));
        Assert.Contains("this is not a way to combine values", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void AKeywordLooksUpInAColumnOfMaps() => Assert.Equal(
        "(\"Ada\" \"Alan\")",
        Eval("(require lispish.frames :as f)\n"
             + "(define s (f/columns :user #({:name \"Ada\"} {:name \"Alan\"})))\n"
             + "(apply list (f/column (f/with s :name (:name :user)) :name))"));

    [Theory]
    [InlineData("(spawn {1 (mutable-dict (:a 1))} 1)", 1)]
    [InlineData("(spawn #((mutable-dict (:a 1))) 0)", 1)]
    [InlineData("(spawn {1 2} 1)", 0)]
    public void SpawnWarnsOfAMutableLookup(string source, int warnings)
    {
        using var evaluator = new Evaluator();
        var said = new List<string>();
        evaluator.SharingWarning = said.Add;
        evaluator.EvalAll(source);
        Assert.Equal(warnings, said.Count);
        evaluator.StopProcesses();
    }
}
