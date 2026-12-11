using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public sealed class Secretive
{
    private readonly int _secret = 42;
    public int Public => _secret - _secret;
}

public class DotNetVisibilityTests
{
    // .NET's visibility rules are kept; reflection is the way round them, as it is in C#.
    [Fact]
    public void Private_members_are_read_with_reflection() => Assert.Equal("42", Eval(
        "(define s (new Lispish.Tests.Secretive)) "
        + "(define flags (System.Enum:Parse<System.Reflection.BindingFlags> \"NonPublic, Instance\")) "
        + "(.GetValue (.GetField (.GetType s) \"_secret\" flags) s)"));

    [Fact]
    public void Private_members_are_not_members() => Fails(
        "Lispish.Tests.Secretive has no public instance member named _secret",
        "(._secret (new Lispish.Tests.Secretive))");
}
