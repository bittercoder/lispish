namespace Lispish.Tests;

public class Attributed
{
    private const string Positive = "(Integer :min 1)";

    public Attributed() { }

    public Attributed([LispishType(1, Positive)] long size) => Size = size;

    public long Size { get; }

    public static long Twice([LispishType(1, Positive)] long n) => n * 2;

    [return: LispishType(1, Positive)]
    public static long Less(long n) => n - 1;

    public static long Sum([LispishType(1, "(List (Integer :min 1))")] IReadOnlyList<long> items) => items.Sum();

    public static long Count([LispishType(1, "(List (Integer :min 1) :min-length 2)")] IReadOnlyList<long> items) => items.Count;

    public static long First([LispishType(1, "(Array (Integer :min 1))")] long[] items) => items[0];

    [return: LispishType(1, "(Seq Integer)")]
    public static IEnumerable<long> Endless()
    {
        while (true) yield return 1;
    }

    public long Plus([LispishType(1, Positive)] long n) => Size + n;

    public static long Many([LispishType(1, "(Array (Integer :min 1))")] params long[] items) => items.Length;
}

/// <summary>What a member of C#'s declares with its attribute is checked when it is called.</summary>
public class MemberSignatureTypeTests
{
    [Theory]
    [InlineData("(Lispish.Tests.Attributed:Twice 0)", "Lispish.Tests.Attributed:Twice: n must be (Integer :min 1), but was given 0, an Integer")]
    [InlineData("(Lispish.Tests.Attributed:Less 1)", "Lispish.Tests.Attributed:Less: the result must be (Integer :min 1), but is 0, an Integer")]
    [InlineData("(new Lispish.Tests.Attributed 0)", "new Lispish.Tests.Attributed: size must be (Integer :min 1), but was given 0, an Integer")]
    [InlineData("(.Plus (new Lispish.Tests.Attributed) 0)", ".Plus: n must be (Integer :min 1), but was given 0, an Integer")]
    [InlineData("(Lispish.Tests.Attributed:Sum (list 1 0))", "Lispish.Tests.Attributed:Sum: items must be (List (Integer :min 1)), but was given (1 0), a List")]
    [InlineData("(Lispish.Tests.Attributed:Count (list 1))", "Lispish.Tests.Attributed:Count: items must be")]
    [InlineData("(Lispish.Tests.Attributed:First [0])", "Lispish.Tests.Attributed:First: items must be")]
    [InlineData("(Lispish.Tests.Attributed:Many 1 0)", "Lispish.Tests.Attributed:Many: items must be (Array (Integer :min 1)), but was given (1 0)")]
    public void WhatDoesNotFitIsRefused(string code, string message)
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(code));

        Assert.StartsWith(message, error.Message);
    }

    [Theory]
    [InlineData("(Lispish.Tests.Attributed:Twice 2)", "4")]
    [InlineData("(Lispish.Tests.Attributed:Less 3)", "2")]
    [InlineData("(Lispish.Tests.Attributed:Sum (list 1 2))", "3")]
    [InlineData("(Lispish.Tests.Attributed:Many 1 2)", "2")]
    [InlineData("(Lispish.Tests.Attributed:First [1 2])", "1")]
    [InlineData("(first (Lispish.Tests.Attributed:Endless))", "1")]
    [InlineData("(.Plus (new Lispish.Tests.Attributed 1) 2)", "3")]
    public void WhatFitsIsPassed(string code, string result)
    {
        using var evaluator = new Evaluator();

        Assert.Equal(result, evaluator.EvalAll(code).ToSyntax());
    }
}
