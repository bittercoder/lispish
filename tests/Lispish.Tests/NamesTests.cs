using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Lispish;

namespace Lispish.Tests;

public class NamesTests
{
    private static SExprBase Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result;
    }

    private static string[] Items(string source) => [.. ((List)Eval(source)).Select(x => x.ToSyntax())];

    [Fact]
    public void ListsARecordTypeAndItsFunctions() => Assert.Equal(
        [
            "#<record-type point>",
            "#<function point>",
            "#<function point-x>",
            "#<function point-y>",
            "#<function point?>"
        ],
        Items("(defrecord point (x y)) (names :match \"point\")"));

    [Theory]
    [InlineData(":special-form", "#<special-form defrecord>")]
    [InlineData(":function", "#<function +>")]
    [InlineData(":generic", "#<generic area>")]
    [InlineData(":protocol", "#<protocol seq>")]
    [InlineData(":record-type", "#<record-type dotnet-type>")]
    [InlineData(":built-in-type", "#<built-in-type int>")]
    [InlineData(":value", "#<value answer>")]
    public void CanBeNarrowedToAKind(string kind, string expected)
    {
        var items = Items($"(defgeneric area (shape)) (define answer 42) (names {kind})");
        Assert.Contains(expected, items);
        Assert.All(items, i => Assert.StartsWith($"#<{kind[1..]} ", i));
    }

    [Fact]
    public void KindsCombine()
    {
        var items = Items("(names :special-form :built-in-type)");
        Assert.Contains("#<special-form if>", items);
        Assert.Contains("#<built-in-type list>", items);
        Assert.DoesNotContain("#<function +>", items);
    }

    [Fact]
    public void TakesTheOtherQueryOptions() => Assert.Equal(
        ["#<special-form defclass>", "#<special-form defexception>"],
        Items("(names :special-form :match \"def\" :skip 0 :limit 2)"));

    [Theory]
    [InlineData("(lispish-name-name n)", "if")]
    [InlineData("(lispish-name-kind n)", ":special-form")]
    [InlineData("(lispish-name? n)", "true")]
    public void NamesAreRecords(string source, string expected) => Assert.Equal(
        expected, Eval($"(define n (first (names :special-form :match \"if\"))) {source}").ToSyntax());

    [Fact]
    public void IncludesNamesLocalToWhereItIsCalled() => Assert.Equal(
        ["#<value local-thing>"], Items("(define f (lambda (local-thing) (names :match \"local-thing\"))) (f 1)"));

    // A form runs from its descriptor or from a case of the switch, which can't be enumerated, so is read from the source.
    [Fact]
    public void ListsEverySpecialFormTheEvaluatorHandles()
    {
        var cases = Regex.Matches(File.ReadAllText(EvaluatorSource()), "case \"([^\"]+)\"(?: when [^:\n]+)?:")
            .Select(m => m.Groups[1].Value);
        var registered = Evaluator.CoreForms.Names.Where(n => Evaluator.CoreForms.Find(n)!.Evaluate is not null);
        Assert.Equal(cases.Concat(registered).Order(StringComparer.Ordinal),
            Evaluator.SpecialForms.Order(StringComparer.Ordinal));
    }

    private static string EvaluatorSource([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Lispish", "Evaluator.cs");
}
