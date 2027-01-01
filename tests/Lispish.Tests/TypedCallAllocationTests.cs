namespace Lispish.Tests;

public class TypedCallAllocationTests
{
    private static long Fib(string definition)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(definition);
        var call = Parser.Parse("(fib 12)");
        return Allocations.Of(() => evaluator.Eval(call));
    }

    // (fib 12) makes 465 calls.
    private const int Calls = 465;

    [Fact]
    public void DeclaredParametersAllocateNothing()
    {
        var plain = Fib("(defn fib [n] (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))");
        var typed = Fib("(defn fib [(n :type Integer)] (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))");

        Assert.InRange((typed - plain) / Calls, 0, 8);
    }

    // What is left is the note that the result is still to be checked.
    [Fact]
    public void ADeclaredResultAllocatesOnlyWhatRemembersIt()
    {
        var plain = Fib("(defn fib [n] (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))");
        var typed = Fib("(defn fib [n] :returns Integer (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))");

        Assert.InRange((typed - plain) / Calls, 0, 64);
    }

    private static long Extra(string declarations, string plain, string typed, string call)
    {
        long Of(string definition)
        {
            using var evaluator = new Evaluator();
            evaluator.EvalAll(declarations + definition);
            var parsed = Parser.Parse(call);
            return Allocations.Of(() => evaluator.Eval(parsed));
        }

        return Of(typed) - Of(plain);
    }

    [Theory]
    [InlineData("(defunion shape (circle r) (dot))", "shape", "(circle 1)")]
    [InlineData("(defrecord item [n])", "item", "(item 1)")]
    [InlineData("(defunion Box<A> (empty) (full (v :type A)))", "(Box Int32)", "(full 1)")]
    public void AParameterOfARecordOrUnionAllocatesNothing(string declaration, string type, string value)
    {
        var extra = Extra(declaration + "(def x " + value + ")", "(defn f [a] a)",
            "(defn f [(a :type " + type + ")] a)", "(f x)");

        Assert.Equal(0, extra);
    }

    [Theory]
    [InlineData("Integer", "1")]
    [InlineData("String", "\"a\"")]
    public void ExpectingABuiltInTypeAllocatesNothing(string type, string value)
    {
        var extra = Extra("(def x " + value + ")", "(defn f [] (do x))", "(defn f [] (expect " + type + " x))", "(f)");

        Assert.InRange(extra, long.MinValue, 0);
    }
}

// A check that is answered without running anything refuses what it refused before.
public class CheapTypeCheckTests
{
    [Theory]
    [InlineData("(defunion a (x) (y)) (defunion b (z) (w)) (defn f [(v :type a)] v) (f (z))")]
    [InlineData("(defunion a (x) (y)) (defn f [(v :type a)] v) (defunion a (x) (y) (z)) (f (z))")]
    [InlineData("(defunion a (x) (y)) (defn a? [v] false) (defn f [(v :type a)] v) (f (x))")]
    [InlineData("(defunion a (x) (y)) (def c (x)) (defn x? [v] false) (defn f [(v :type a)] v) (f c)")]
    [InlineData("(expect (match-arg x :a Integer) 1)")]
    [InlineData("(defrecord String [n]) (expect String \"a\")")]
    [InlineData("(expect Integer \"a\")")]
    public void AValueOfAnotherTypeIsRefused(string code)
    {
        using var evaluator = new Evaluator();

        Assert.Throws<EvalException>(() => evaluator.EvalAll(code));
    }

    [Fact]
    public void ARecordNamedAsABuiltInTypeIsWhatExpectAsksFor()
    {
        using var evaluator = new Evaluator();

        evaluator.EvalAll("(defrecord String [n]) (expect String (String 1))");
    }
}
