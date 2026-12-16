#if NET11_0_OR_GREATER
using System.Reflection;
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

/// <summary>
/// <c>(defunion Name :struct Type...)</c> makes a struct union, as C# 15's <c>union</c> is, and every union Lispish
/// makes has C#'s non-boxing members: <c>HasValue</c>, and a <c>TryGetValue</c> for each case type.
/// </summary>
public class UnionShapeTests
{
    private const string Struct = "(defunion Num :struct System.Int64 System.String) ";
    private const string Class = "(defunion Num System.Int64 System.String) ";

    private static Type Made(string source)
    {
        var evaluator = new Evaluator();
        foreach (var form in Parser.ParseAll(source)) evaluator.Eval(form);
        return Evaluator.DefinedAssemblies().SelectMany(a => a.GetTypes()).Last(t => t.Name.StartsWith("Num"));
    }

    [Theory]
    [InlineData(Struct + "(.IsValueType (typeof Num))", "true")]
    [InlineData(Class + "(.IsValueType (typeof Num))", "false")]
    [InlineData(Struct + "(.Value (new Num 5))", "5")]
    [InlineData(Struct + "(union-value (new Num \"a\"))", "\"a\"")]
    [InlineData(Struct + "(match (new Num 5) (long n) (+ n 1) (string s) 0)", "6")]
    [InlineData(Struct + "(match (new Num \"a\") (long n) (+ n 1) (string s) (count s))", "1")]
    [InlineData(Struct + "(count (.GetCustomAttributes (typeof Num) false))", "1")]
    public void AStructUnionHoldsAndMatchesLikeAClassOne(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void AStructUnionIsAUnionToCSharp()
    {
        var type = Made(Struct);
        Assert.True(type.IsValueType);
        Assert.True(typeof(System.Runtime.CompilerServices.IUnion).IsAssignableFrom(type));
        var empty = Activator.CreateInstance(type)!; // default(Num) holds nothing
        Assert.Null(((System.Runtime.CompilerServices.IUnion)empty).Value);
    }

    [Theory]
    [InlineData(Struct)]
    [InlineData(Class)]
    public void HasValueSaysWhetherTheUnionHoldsAnything(string source)
    {
        var type = Made(source);
        var has = type.GetProperty("HasValue")!;
        Assert.Equal(typeof(bool), has.PropertyType);
        Assert.True((bool)has.GetValue(Activator.CreateInstance(type, 5L))!);
        if (type.IsValueType) Assert.False((bool)has.GetValue(Activator.CreateInstance(type))!);
        Assert.False((bool)has.GetValue(type.GetConstructor([typeof(string)])!.Invoke([null]))!);
    }

    [Theory]
    [InlineData(Struct)]
    [InlineData(Class)]
    public void TryGetValueReadsACaseWithoutAskingForTheObject(string source)
    {
        var type = Made(source);
        var union = Activator.CreateInstance(type, 5L)!;
        var longs = type.GetMethod("TryGetValue", [typeof(long).MakeByRefType()])!;
        var texts = type.GetMethod("TryGetValue", [typeof(string).MakeByRefType()])!;
        Assert.True(longs.GetParameters()[0].IsOut);

        object?[] number = [null];
        Assert.True((bool)longs.Invoke(union, number)!);
        Assert.Equal(5L, number[0]);

        object?[] text = ["old"];
        Assert.False((bool)texts.Invoke(union, text)!);
        Assert.Null(text[0]);

        var named = Activator.CreateInstance(type, "a")!;
        text = [null];
        Assert.True((bool)texts.Invoke(named, text)!);
        Assert.Equal("a", text[0]);
        number = [9L];
        Assert.False((bool)longs.Invoke(named, number)!);
        Assert.Equal(0L, number[0]);
    }

    [Fact]
    public void ACaseThatIsAValueTypeIsStoredAsItself()
    {
        var fields = Made(Struct).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.Contains(fields, f => f.FieldType == typeof(long));
    }

    [Fact]
    public void OnlyAUnionOfTypesTakesAShape() =>
        Assert.Contains("only a union of .NET types",
            Assert.Throws<EvalException>(() => Eval("(defunion S :struct (circle r) (dot))")).Detail);
}
#endif
