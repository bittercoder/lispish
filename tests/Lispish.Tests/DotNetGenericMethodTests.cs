using Lispish;

namespace Lispish.Tests;

public class DotNetGenericMethodTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    private const string Ints =
        "(define l (new System.Collections.Generic.List<System.Int32>)) (.Add l 3) (.Add l 1) ";

    [Theory]
    // type arguments given
    [InlineData("(.Length (System.Array:Empty<System.Int32>))", "0")]
    [InlineData("(Lispish.Tests.GenericFixture:Pair<System.String,System.Int32> \"a\" 1)",
        "\"String Int32\"")]
    [InlineData("(Lispish.Tests.GenericFixture:Name<System.Int32> 1)", "\"Int32\"")]
    [InlineData("(System.Enum:TryParse<System.DayOfWeek> \"Friday\")", "(true #<System.DayOfWeek>)")]
    [InlineData("(.Make<System.Int32> (new Lispish.Tests.GenericFixture))", "0")] // an instance method
    // type arguments inferred
    [InlineData("(Lispish.Tests.GenericFixture:Name 1)", "\"Int64\"")]
    [InlineData("(Lispish.Tests.GenericFixture:Name \"a\")", "\"String\"")]
    [InlineData("(Lispish.Tests.GenericFixture:Pair \"a\" 2.5)", "\"String Double\"")]
    [InlineData(Ints + "(Lispish.Tests.GenericFixture:First l)", "3")] // from a type it implements
    [InlineData(Ints + "(System.Array:IndexOf (.ToArray l) 1)", "1")] // the array settles T
    [InlineData("(Lispish.Tests.GenericFixture:Count 1 2 3)", "3")] // params
    [InlineData("(Lispish.Tests.GenericFixture:Choose 1)", "\"plain\"")] // not generic is preferred
    [InlineData("(map Lispish.Tests.GenericFixture:Name '(1 \"a\"))", "(\"Int64\" \"String\")")]
    public void Calls(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("No System.Array:Empty method takes ()", "(System.Array:Empty)")] // nothing to infer from
    [InlineData("No Lispish.Tests.GenericFixture:Name method takes (nil)", "(Lispish.Tests.GenericFixture:Name nil)")]
    [InlineData("No System.Array:Empty<System.Int32,System.Int32> method takes ()",
        "(System.Array:Empty<System.Int32,System.Int32>)")]
    [InlineData("Unknown .NET type: No.Such", "(System.Array:Empty<No.Such>)")]
    [InlineData("No System.Enum:TryParse<System.String> method takes (\"a\")",
        "(System.Enum:TryParse<System.String> \"a\")")] // breaks the constraint
    public void Errors(string message, string source) => Fails(message, source);
}

public class GenericFixture
{
    public static string Pair<TA, TB>(TA a, TB b) => $"{typeof(TA).Name} {typeof(TB).Name}";
    public static string Name<T>(T value) => typeof(T).Name;
    public static T First<T>(IEnumerable<T> items) => items.First();
    public static int Count<T>(params T[] items) => items.Length;
    public static string Choose<T>(T value) => "generic";
    public static string Choose(long value) => "plain";
    public T? Make<T>() => default;
}
