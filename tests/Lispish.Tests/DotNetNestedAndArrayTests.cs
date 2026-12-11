using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DotNetNestedAndArrayTests
{
    [Theory]
    [InlineData("(.ToString System.Environment.SpecialFolder:Desktop)", "\"Desktop\"")]
    [InlineData("(.ToString System.Environment+SpecialFolder:Desktop)", "\"Desktop\"")]
    public void Nested(string source, string expected) => Assert.Equal(expected, Eval(source));

    private const string Array = "(define a (.Split \"a,b,c\" \",\")) ";

    [Theory]
    [InlineData("(.Item a 1)", "\"b\"")]
    [InlineData("(set! (.Item a 1) \"z\") (.Item a 1)", "\"z\"")]
    public void Items(string source, string expected) => Assert.Equal(expected, Eval(Array + source));

    [Theory]
    [InlineData(".Item failed: Index was outside the bounds of the array.", "(.Item a 9)")]
    [InlineData(".Item cannot be set to 5", "(set! (.Item a 0) 5)")]
    public void ItemErrors(string message, string source) => Fails(message, Array + source);
}
