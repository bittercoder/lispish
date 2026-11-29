using Lispish;

namespace Lispish.Tests;

public class LinkedListTests
{
    private static IntValue Int(long value) => new(value);

    [Fact]
    public void Cons_PutsAnItemInFrontAndSharesTheRest()
    {
        var tail = new List(Int(2), Int(3));
        var list = List.Cons(Int(1), tail);

        Assert.Equal(Int(1), list.First);
        Assert.Same(tail, list.Rest);
        Assert.Equal(3, list.Count);
        Assert.Equal(2, tail.Count);
        Assert.Equal("(1 2 3)", list.ToSyntax());
    }

    [Fact]
    public void AnEmptyList_HasNoFirstOrRest()
    {
        var empty = new List();

        Assert.True(empty.IsEmpty);
        Assert.Empty(empty);
        Assert.Throws<InvalidOperationException>(() => empty.First);
        Assert.Throws<InvalidOperationException>(() => empty.Rest);
    }

    [Fact]
    public void Items_CanBeEnumeratedAndIndexed()
    {
        var list = new List(Int(1), Int(2), Int(3));

        Assert.Equal<SExprBase>([Int(1), Int(2), Int(3)], list.ToArray());
        Assert.Equal(Int(3), list[2]);
        Assert.Throws<ArgumentOutOfRangeException>(() => list[3]);
        Assert.Throws<ArgumentOutOfRangeException>(() => list[-1]);
    }

    [Fact]
    public void ConsedAndParsedLists_AreEqual()
    {
        var consed = List.Cons(Int(1), List.Cons(Int(2), List.Empty));
        var parsed = Parser.Parse("(1 2)");

        Assert.True(consed.Equals(parsed));
        Assert.Equal(consed.GetHashCode(), parsed.GetHashCode());
    }

    [Fact]
    public void VeryLongLists_DoNotRecurseAlongTheirLength()
    {
        static List Build()
        {
            var list = List.Empty;
            for (var i = 0; i < 1_000_000; i++) list = List.Cons(Int(i), list);
            return list;
        }

        var a = Build();
        var b = Build();

        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.StartsWith("(999999 999998 ", a.ToSyntax());
        Assert.Equal(a.ToSyntax(), a.ToString());
    }

    [Fact]
    public void AParsedList_StartsAtItsParenthesis()
    {
        var list = (List)Parser.Parse(" (a b)");

        Assert.Equal(new SourcePosition(1, 2), list.Position);
        Assert.False(list.Rest.Position.IsKnown); // a tail is not something written in the source
    }
}
