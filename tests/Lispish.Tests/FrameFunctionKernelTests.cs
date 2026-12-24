using Lispish;

namespace Lispish.Tests;

/// <summary>
/// A core function worked out over whole columns gives what calling it a row at a time gives, the errors included. Each
/// program is run both ways, at lengths that leave some rows over beyond the last whole vector.
/// </summary>
public class FrameFunctionKernelTests
{
    private static readonly int[] Lengths = [0, 1, 2, 3, 5, 7, 9, 17, 35, 131];

    private const string Max = "9223372036854775807";
    private const string Min = "-9223372036854775808";

    private static readonly string[] Ints = ["3", "-7", "1", "12", "-2", "9007199254740993", "-9007199254740993"];
    private static readonly string[] Doubles =
        ["0.5", "-0.0", "0.0", "##NaN", "2.5", "-7.25", "##Inf", "##-Inf", "9007199254740992.0", "1e300", "-3.0"];
    private static readonly string[] Decimals = ["1.50M", "-2.25M", "0.00M", "7M", "-0.0M", "123456789.123M"];

    // One value that is apart from the rest, put first and then last, so that both a vector and what is left meet it.
    private static readonly string[] Edges = ["0", "-1", Max, Min];

    private static IEnumerable<string> Column(string[] from, int length, int offset, bool nils) =>
        Enumerable.Range(0, length).Select(i => nils && (i + offset) % 4 == 1 ? "nil" : from[(i * 3 + offset) % from.Length]);

    private static string Vector(IEnumerable<string> cells) => $"#({string.Join(' ', cells)})";

    // Frames of the columns i and j of ints, d and e of doubles, and m and n of decimals.
    private static IEnumerable<string> Frames()
    {
        foreach (var length in Lengths)
        {
            foreach (var nils in new[] { false, true })
                yield return Frame(Column(Ints, length, 0, nils), Column(Ints, length, 2, nils), length, nils);
            if (length == 0) continue;
            foreach (var edge in Edges)
                foreach (var at in new[] { 0, length - 1 })
                {
                    var i = Column(Ints, length, 0, false).ToArray();
                    var j = Column(Ints, length, 2, false).ToArray();
                    i[at] = edge;
                    yield return Frame(i, j, length, false);
                    // And as the divisor, over the smallest int, which -1 overflows.
                    j[at] = edge;
                    i[at] = Min;
                    yield return Frame(i, j, length, false);
                }
        }

        // Nothing but nil.
        yield return "(f/columns :i #(nil nil) :j #(1 2) :d #(nil nil) :e #(1.0 2.0) :m #(nil nil) :n #(1M 2M))";
    }

    private static string Frame(IEnumerable<string> i, IEnumerable<string> j, int length, bool nils) =>
        $"(f/columns :i {Vector(i)} :j {Vector(j)} :d {Vector(Column(Doubles, length, 0, nils))} "
        + $":e {Vector(Column(Doubles, length, 4, nils))} :m {Vector(Column(Decimals, length, 0, nils))} "
        + $":n {Vector(Column(Decimals, length, 1, nils))})";

    // What the program comes to, or how it fails, with where.
    private static string Outcome(Evaluator evaluator, string source)
    {
        try
        {
            return evaluator.EvalAll(source).ToSyntax();
        }
        catch (EvalException e)
        {
            return $"{e.Position.Line}:{e.Position.Column} {e.Message}";
        }
    }

    private static void AssertSameBothWays(string expression)
    {
        using var fast = new Evaluator();
        using var slow = new Evaluator { NoFrameLoops = true };
        foreach (var frame in Frames())
        {
            var source = $"""
                (require lispish.frames :as f)
                (define made (f/with {frame} :x {expression}))
                (list (f/column made :x) (f/cell (f/schema made) 6 :type))
                """;
            var expected = Outcome(slow, source);
            var actual = Outcome(fast, source);
            Assert.True(expected == actual, $"{expression} of {frame}\n{expected}\nbut over whole columns\n{actual}");
        }
    }

    [Theory]
    [InlineData("inc")]
    [InlineData("dec")]
    [InlineData("abs")]
    [InlineData("zero?")]
    [InlineData("pos?")]
    [InlineData("neg?")]
    [InlineData("even?")]
    [InlineData("odd?")]
    [InlineData("double")]
    [InlineData("int")]
    public void AFunctionOfOneNumber(string function)
    {
        foreach (var column in new[] { ":i", ":d", ":m" }) AssertSameBothWays($"({function} {column})");
    }

    [Theory]
    [InlineData("quot")]
    [InlineData("rem")]
    [InlineData("mod")]
    [InlineData("min")]
    [InlineData("max")]
    public void AFunctionOfTwoNumbers(string function)
    {
        foreach (var (a, b) in new[]
                 {
                     (":i", ":j"), (":d", ":e"), (":m", ":n"), (":i", ":d"), (":d", ":i"), (":i", ":m"), (":m", ":i"),
                     (":d", ":m"), (":i", "3"), ("3", ":i"), (":i", "0"), (":i", "-1"), (":d", "0"), (":i", "0.0"),
                     (":d", "2"), (":i", "nil"), (":i", "1/2")
                 })
            AssertSameBothWays($"({function} {a} {b})");
    }

    [Theory]
    [InlineData("min")]
    [InlineData("max")]
    public void TheSmallestAndLargestOfSeveral(string function)
    {
        foreach (var arguments in new[] { ":i :j 0", ":d :e -0.0", ":i :d :j", ":d :i 9007199254740992.0", ":m :n :i", ":i :j :i :j" })
            AssertSameBothWays($"({function} {arguments})");
    }

    [Theory]
    [InlineData("(inc :i)")]
    [InlineData("(dec :d)")]
    [InlineData("(abs :m)")]
    [InlineData("(quot :i 3)")]
    [InlineData("(min :i :d 4)")]
    [InlineData("(max :i :i)")]
    [InlineData("(rem :i 3)")]
    [InlineData("(mod :d -3)")]
    [InlineData("(even? :i)")]
    [InlineData("(odd? :d)")]
    [InlineData("(zero? :m)")]
    [InlineData("(pos? :i)")]
    [InlineData("(neg? :d)")]
    [InlineData("(double :i)")]
    [InlineData("(int :d)")]
    public void NoRowIsCalledFor(string expression)
    {
        Assert.Equal(0, RowsCalled("", expression));
    }

    [Theory]
    [InlineData("(define (+ a b) 42)", "(+ :i 1)")]
    [InlineData("(define (inc x) 42)", "(inc :i)")]
    [InlineData("(define (min a b) 42)", "(min :i 4)")]
    [InlineData("(set! even? (lambda (x) 42))", "(even? :i)")]
    public void WhatTheProgramChangedIsUsed(string change, string expression)
    {
        using var fast = new Evaluator();
        using var slow = new Evaluator { NoFrameLoops = true };
        var source = Column(change, expression);
        Assert.Equal(Outcome(slow, source), Outcome(fast, source));
        Assert.True(RowsCalled(change, expression) > 0);
    }

    // Given another of the language's operators, the name is that operator, over a column as anywhere.
    [Fact]
    public void AnOperatorGivenAnotherIsThatOne()
    {
        using var changed = new Evaluator();
        using var plain = new Evaluator();
        Assert.Equal(Outcome(plain, Column("", "(- :i 1)")), Outcome(changed, Column("(set! + -)", "(+ :i 1)")));
    }

    // The core library goes on calling its own, so what it does is the same whatever the program changes.
    [Theory]
    [InlineData("(define (+ a b) 42)", "(inc :i)")]
    [InlineData("(set! + -)", "(inc :i)")]
    [InlineData("(define (- a b) 42)", "(dec :i)")]
    [InlineData("(define (< a b) true)", "(abs :i)")]
    [InlineData("(define (neg? x) true)", "(abs :i)")]
    [InlineData("(define (< a b) true)", "(min :i 4)")]
    [InlineData("(define (> a b) true)", "(max :i 4)")]
    [InlineData("(define (number? x) false)", "(min :i 4)")]
    [InlineData("(define (/ a b) 42)", "(quot :d 2)")]
    [InlineData("(define (quot a b) 100)", "(rem :i 2)")]
    [InlineData("(define (quot a b) 100)", "(mod :i 2)")]
    [InlineData("(define (rem a b) 1)", "(even? :i)")]
    [InlineData("(define (= a b) true)", "(zero? :i)")]
    public void WhatTheLanguagesFunctionsCallIsNotChangedByTheProgram(string change, string expression)
    {
        using var changed = new Evaluator();
        using var rows = new Evaluator { NoFrameLoops = true };
        using var plain = new Evaluator();
        var expected = Outcome(plain, Column("", expression));
        Assert.Equal(expected, Outcome(changed, Column(change, expression)));
        Assert.Equal(expected, Outcome(rows, Column(change, expression)));
        Assert.Equal(0, RowsCalled(change, expression));
    }

    private static string Column(string change, string expression) => $"""
        (require lispish.frames :as f)
        {change}
        (f/column (f/with (f/columns :i #(5 -7 9) :d #(5.0 -7.0 9.0)) :x {expression}) :x)
        """;

    private static long RowsCalled(string change, string expression)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"""
            (require lispish.frames :as f)
            {change}
            (define t (f/columns :i #(5 -7 9) :d #(5.0 -7.0 9.0) :m #(5M -7M 9M)))
            """);
        var before = evaluator.FrameRowsCalled;
        Outcome(evaluator, $"(f/with t :x {expression})");
        return evaluator.FrameRowsCalled - before;
    }
}
