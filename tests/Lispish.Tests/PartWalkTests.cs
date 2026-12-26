using Lispish;

namespace Lispish.Tests;

/// <summary>The items written in a form, each with the part of it that it is.</summary>
public class PartWalkTests
{
    private static PartWalk Walk(string source)
    {
        var form = (List)Parser.Parse(source);
        return PartWalk.Of(form, Evaluator.SpecialFormOf(((Symbol)form.First).Name)!);
    }

    private static List<PartItem> Items(PartWalk walk)
    {
        var items = new List<PartItem>();
        foreach (var item in walk) items.Add(item);
        return items;
    }

    private static string Show(PartWalk walk) => string.Join(" ", Items(walk).Select(item =>
    {
        if (item.TryGroup(out var members)) return $"{item.Index}:({Show(members)})";
        var after = item.NameBoundAfter is { } name ? $"<{name.ToSyntax()}" : "";
        return $"{item.Index}:{item.Code.ToSyntax()}:{item.Part.Role}{after}";
    }));

    [Fact]
    public void EachItemIsGivenItsPart() => Assert.Equal("1:a:Value 2:b:Code 3:c:Code", Show(Walk("(if a b c)")));

    [Fact]
    public void ANameBoundAfterItsValueIsGivenWithTheValue() =>
        Assert.Equal("1:(1:1:Code<x 3:2:Code<y) 2:(f x):Code", Show(Walk("(let (x 1 y 2) (f x))")));

    [Fact]
    public void TheWordThatStartsAClauseIsNotOneOfItsItems() =>
        Assert.Equal("1:a:Code 2:(1:b:Code)", Show(Walk("(try a (finally b))")));

    [Fact]
    public void AnEmptyListWhereAGroupGoesIsNotOne()
    {
        var bindings = Items(Walk("(let () 1)"))[0];
        Assert.False(bindings.TryGroup(out _));
    }

    [Fact]
    public void WalkingAllocatesNothing()
    {
        var form = (List)Parser.Parse("(let (x 1 y 2) (+ x y))");
        var descriptor = Evaluator.SpecialFormOf("let")!;
        Count(form, descriptor);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var count = Count(form, descriptor);
        Assert.Equal((3, 0L), (count, GC.GetAllocatedBytesForCurrentThread() - before));

        static int Count(List form, Evaluator.SpecialForm descriptor)
        {
            var count = 0;
            foreach (var item in PartWalk.Of(form, descriptor))
                if (item.TryGroup(out var members))
                    foreach (var _ in members) count++;
                else count++;
            return count;
        }
    }
}
