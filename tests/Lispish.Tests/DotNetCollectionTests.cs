using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DotNetCollectionTests
{
    [Theory]
    [InlineData("(.Count (new System.Collections.Generic.List<System.Int32> '(1 2)))", "2")]
    [InlineData("(.Item (new System.Collections.Generic.List<System.String> (map (fn [x] x) '(\"a\"))) 0)", "\"a\"")]
    [InlineData("(.Count (new System.Collections.Generic.HashSet<System.Int32> '(1 1 2)))", "2")]
    [InlineData("(.Count (new System.Collections.Generic.Queue<System.Int64> '(1 2 3)))", "3")]
    [InlineData("(def l (new System.Collections.Generic.List<System.Int32>)) (.AddRange l '(4 5)) (.Count l)", "2")]
    [InlineData("(.Count (new System.Collections.Generic.List<System.Int32> 5))", "0")] // still the capacity
    [InlineData("(.Length (System.Linq.Enumerable:ToArray<System.Int32> '(1 2)))", "2")]
    public void Converts(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void Rejects_elements_that_do_not_fit() => Fails(
        "No new System.Collections.Generic.List<System.Int32> method takes ((\"a\"))",
        "(new System.Collections.Generic.List<System.Int32> '(\"a\"))");
}

public static class CollectionFixture
{
    public static int Total(System.Collections.Generic.List<int> items) => items.Sum();
    public static int Size(HashSet<string> items) => items.Count;
    public static string Top(Stack<string> items) => items.Peek();
    public static System.Collections.Generic.List<T> Same<T>(System.Collections.Generic.List<T> items) => items;
}

public class DotNetCollectionParameterTests
{
    [Theory]
    [InlineData("(Lispish.Tests.CollectionFixture:Total (cast System.Collections.Generic.List<System.Int32> '(1 2 3)))", "6")]
    [InlineData("(Lispish.Tests.CollectionFixture:Total (new System.Collections.Generic.List<System.Int32> (map (fn [x] x) '(1 2))))", "3")]
    [InlineData("(Lispish.Tests.CollectionFixture:Size (mutable-set \"a\" \"a\"))", "1")]
    [InlineData("(Lispish.Tests.CollectionFixture:Top (new System.Collections.Generic.Stack<System.String> '(\"a\" \"b\")))", "\"b\"")]
    [InlineData("(.Count (Lispish.Tests.CollectionFixture:Same (new System.Collections.Generic.List<System.Int32> '(1 2))))", "2")]
    public void Converts(string source, string expected) => Assert.Equal(expected, Eval(source));
}
