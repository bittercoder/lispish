#if NET11_0_OR_GREATER
using System.Reflection;
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

/// <summary>
/// <c>(defunion Name :struct Type...)</c> makes a struct union, as C# 15's <c>union</c> is, and every union Lispish
/// makes has C#'s non-boxing members: <c>HasValue</c>, and a <c>TryGetValue</c> for each case type.
/// </summary>
public class UnionShapeTests : IDisposable
{
    private readonly Evaluator _evaluator = new();

    public void Dispose() => _evaluator.Dispose();

    private const string Struct = "(defunion Num :struct System.Int64 System.String) ";
    private const string Class = "(defunion Num System.Int64 System.String) ";

    // The type that the source made, as the program sees it, as tests run side by side and make types of the same name.
    // The evaluator is the caller's, which disposes it when it is finished with the type.
    internal static Type TypeOfNum(Evaluator evaluator, string source)
    {
        object? last = null;
        foreach (var form in Parser.ParseAll(source + " (typeof Num)")) last = evaluator.Eval(form);
        return (Type)((DotNetObject)last!).Value!;
    }

    private Type Made(string source)
    {
        return TypeOfNum(_evaluator, source);
    }

    [Theory]
    [InlineData(Struct + "(.IsValueType (typeof Num))", "true")]
    [InlineData(Class + "(.IsValueType (typeof Num))", "false")]
    [InlineData(Struct + "(.Value (new Num 5))", "5")]
    [InlineData(Struct + "(union-value (new Num \"a\"))", "\"a\"")]
    [InlineData(Struct + "(match (new Num 5) (long n) (+ n 1) (string s) 0)", "6")]
    [InlineData(Struct + "(match (new Num \"a\") (long n) (+ n 1) (string s) (count s))", "1")]
    [InlineData(Struct + "(count (.GetCustomAttributes (typeof Num) false))", "2")]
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
    public void AStrayStructIsSaidToGoFirst() =>
        Assert.Contains(":struct is written first",
            Assert.Throws<EvalException>(() => Eval("(defunion U System.Int64 :struct System.String)")).Detail);

    [Fact]
    public void OnlyAUnionOfTypesCanBeAStruct() =>
        Assert.Contains("a union of records does not take :struct",
            Assert.Throws<EvalException>(() => Eval("(defunion S :struct (circle r) (dot))")).Detail);
}

/// <summary>The members of a union of records, which each of its cases is given.</summary>
public class RecordUnionMemberTests
{
    private const string Shape = """
        (defunion shape (circle r) (square s)
          (:members
            (method Area [this] Object (match this (circle r) (* 3 r r) (square s) (* s s)))
            (property Kind String (get [this] "shape"))))
        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(.Area (circle 2))", "12")]
    [InlineData("(.Area (square 3))", "9")]
    [InlineData("(.Kind (square 1))", "\"shape\"")]
    public void EveryCaseHasTheMembersWhichCanMatchOnTheUnion(string call, string result) =>
        Assert.Equal(result, Eval(Shape + call));

    [Fact]
    public void ALoneCaseNamedAsItsUnionHasThem() =>
        Assert.Equal("5", Eval(
            "(defunion wrap (wrap x) (:members (method Peek [this] Object (match this (wrap v) v)))) (.Peek (wrap 5))"));

    [Fact]
    public void AnInterfaceIsImplementedByEveryCase() =>
        Assert.Equal("2", Eval("""
            (definterface Sized (Size [this] Int32))
            (defunion shape (circle r) (square s) (:members (:implements Sized) (method Size [this] Int32 2)))
            (.Size (square 1))
            """));

    [Fact]
    public void StaticsAreRefused()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() =>
            evaluator.EvalAll("(defunion shape (circle r) (:members (static Unit [] Object (circle 1))))"));

        Assert.Contains("a union of records takes no statics", error.Detail);
    }
}

/// <summary>A union's body: <c>(:members ...)</c> gives it the methods, properties and statics that C#'s union body does.</summary>
public class UnionBodyTests
{
    private const string Body = """
        (:members
          (method Describe [this] string
            (match this (long n) (str "n" n) (string s) s))
          (method Plus [this (by long)] long
            (match this (long n) (+ n by) (string s) by))
          (property Label string (get [this] (str "<" (.Describe this) ">")))
          (static Of [(n long)] Num (new Num n)))
        """;

    private static string Num(string shape) => $"(defunion Num {shape} System.Int64 System.String {Body}) ";

    [Theory]
    [InlineData("", "\"n5\"")]
    [InlineData(":struct", "\"n5\"")]
    public void AMethodSeesTheUnion(string shape, string expected) =>
        Assert.Equal(expected, Eval(Num(shape) + "(.Describe (new Num 5))"));

    [Theory]
    [InlineData("", "(.Plus (new Num 5) 2)", "7")]
    [InlineData(":struct", "(.Plus (new Num 5) 2)", "7")]
    [InlineData(":struct", "(.Plus (new Num \"a\") 2)", "2")]
    [InlineData(":struct", "(.Label (new Num \"a\"))", "\"<a>\"")]
    [InlineData("", "(.Label (new Num 1))", "\"<n1>\"")]
    [InlineData(":struct", "(.Describe (Num:Of 9))", "\"n9\"")]
    public void AMemberTakesArgumentsAndIsAPropertyOrStatic(string shape, string call, string expected) =>
        Assert.Equal(expected, Eval(Num(shape) + call));

    [Fact]
    public void CSharpCanCallTheMembers()
    {
        using var evaluator = new Evaluator();
        var type = UnionShapeTests.TypeOfNum(evaluator, Num(":struct"));
        var union = Activator.CreateInstance(type, 5L)!;
        Assert.Equal("n5", type.GetMethod("Describe")!.Invoke(union, null));
        Assert.Equal("<n5>", type.GetProperty("Label")!.GetValue(union));
    }

    [Theory]
    [InlineData("(property Name string)", "a union holds no fields")]
    [InlineData("(constructor [this] 1)", "a union's constructors are its cases")]
    [InlineData("(event Changed System.EventHandler)", "a union holds no fields")]
    [InlineData("(field Name string)", "a union holds no fields")]
    [InlineData("(field Name string :static)", "a union holds no fields")]
    public void AUnionHasNoFieldsOrConstructorsOfItsOwn(string member, string message) =>
        Assert.Contains(message,
            Assert.Throws<EvalException>(() => Eval($"(defunion U System.Int64 (:members {member}))")).Detail);

    [Fact]
    public void OnlyDefclassCanBeClosed() =>
        Assert.Contains("only defclass can be closed",
            Assert.Throws<EvalException>(() => Eval("(defunion U System.Int64 (:members (:closed)))")).Detail);

    [Fact]
    public void MembersGoInOneClause() =>
        Assert.Contains("once",
            Assert.Throws<EvalException>(() => Eval("(defunion U System.Int64 (:members) (:members))")).Detail);
}
#endif
