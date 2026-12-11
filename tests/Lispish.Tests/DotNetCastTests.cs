using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public static class CastFixture
{
    public static string Which(object value) => "object";
    public static string Which(int value) => "int";
    public static string Which(long value) => "long";
    public static string Which(short value) => "short";
    public static string Which(string value) => "string";
    public static string Wide(int value) => "int";
    public static string Wide(long value) => "long";
    public static string Of<T>(T value) => typeof(T).Name;
}

public class DotNetCastTests
{
    [Theory]
    [InlineData("(cast System.Int32 3.7)", "3")]
    [InlineData("(cast System.Int32 -7/2)", "-3")]
    [InlineData("(cast System.Double 1/4)", "0.25")]
    [InlineData("(cast System.Char 65)", "#\\A")]
    [InlineData("(cast System.Int32 #\\A)", "65")]
    [InlineData("(cast System.DayOfWeek 1)", "#<System.DayOfWeek>")]
    [InlineData("(cast System.Int32 (cast System.DayOfWeek 2))", "2")]
    [InlineData("(cast System.String nil)", "nil")]
    [InlineData("(cast System.String \"a\")", "\"a\"")]
    [InlineData("(cast System.Int32? nil)", "nil")]
    [InlineData("(.Month (cast System.DateTimeOffset (new System.DateTime 2020 5 1)))", "5")] // an implicit operator
    [InlineData("(+ (cast System.Int16 2) 1)", "3")]
    public void Casts(string source, string expected) =>
        Assert.Equal(expected, Eval(source.Replace("System.Int32?", "System.Nullable<System.Int32>")));

    [Theory]
    [InlineData("(as System.String \"a\")", "\"a\"")]
    [InlineData("(as System.String 5)", "nil")]
    [InlineData("(as System.Int32 \"5\")", "nil")]
    [InlineData("(as System.Int32 5)", "5")]
    [InlineData("(as System.Byte 300)", "nil")]
    [InlineData("(as System.Int32 3.7)", "nil")] // as never changes a value, where cast would truncate
    [InlineData("(as System.Int32 #\\A)", "nil")]
    [InlineData("(as System.DayOfWeek 1)", "nil")]
    [InlineData("(as System.IDisposable (new System.Version 1 0))", "nil")]
    public void As(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(Lispish.Tests.CastFixture:Which 1)", "\"long\"")]
    [InlineData("(Lispish.Tests.CastFixture:Which (cast System.Int32 1))", "\"int\"")]
    [InlineData("(Lispish.Tests.CastFixture:Which (cast System.Int16 1))", "\"short\"")]
    [InlineData("(Lispish.Tests.CastFixture:Which (cast System.Object 1))", "\"object\"")]
    [InlineData("(Lispish.Tests.CastFixture:Which (cast System.String nil))", "\"string\"")]
    [InlineData("(Lispish.Tests.CastFixture:Which (as System.String 1))", "\"string\"")]
    [InlineData("(Lispish.Tests.CastFixture:Which (cast System.Byte 1))", "\"short\"")] // widened, as C# would
    [InlineData("(Lispish.Tests.CastFixture:Wide (cast System.Int16 1))", "\"int\"")]
    [InlineData("(Lispish.Tests.CastFixture:Of (cast System.Int16 1))", "\"Int16\"")]
    [InlineData("(Lispish.Tests.CastFixture:Of (cast System.IComparable 1))", "\"IComparable\"")]
    [InlineData("(.Add (new System.Collections.Generic.List<System.Int16>) (cast System.Int16 1))", "nil")]
    [InlineData("(.Count (cast System.Collections.ICollection (new System.Collections.Generic.List<System.Int32> '(1))))", "1")]
    [InlineData("(.Count (cast System.Collections.ICollection (.Split \"a,b\" \",\")))", "2")] // explicit on arrays
    public void Choose_overloads(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("cast: cannot cast \"a\" to System.Int32", "(cast System.Int32 \"a\")")]
    [InlineData("cast: cannot cast 300 to System.Byte", "(cast System.Byte 300)")]
    [InlineData("cast: cannot cast nil to System.Int32", "(cast System.Int32 nil)")]
    [InlineData("cast expects (cast Type value)", "(cast System.Int32)")]
    [InlineData("as expects (as Type value)", "(as 1 2)")]
    [InlineData("Unknown .NET type: Nope", "(cast Nope 1)")]
    public void Errors(string message, string source) => Fails(message, source);
}
