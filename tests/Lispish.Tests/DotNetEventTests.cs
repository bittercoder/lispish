using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public sealed class EventFixture
{
    public event EventHandler<string>? Said;
    public static event Action<int>? Shouted;

    public void Say(string words) => Said?.Invoke(this, words);
    public static void Shout(int times) => Shouted?.Invoke(times);
}

public class DotNetEventTests
{
    // The handler appends what it hears to a list.
    private const string Setup =
        "(define f (new Lispish.Tests.EventFixture)) "
        + "(define heard (new System.Collections.Generic.List<System.String>)) "
        + "(define (hear sender words) (.Add heard words)) ";

    private const string Heard = " (map (lambda (x) x) heard)";

    [Theory]
    [InlineData("(add! (.Said f) hear) (.Say f \"a\")", "(\"a\")")]
    [InlineData("(add! (.Said f) hear) (add! (.Said f) hear) (.Say f \"a\")", "(\"a\" \"a\")")]
    [InlineData("(add! (.Said f) hear) (remove! (.Said f) hear) (.Say f \"a\")", "()")]
    [InlineData("(remove! (.Said f) hear) (.Say f \"a\")", "()")]
    [InlineData("(add! (.Said f) (lambda (s w) (.Add heard (.ToUpper w)))) (.Say f \"a\")", "(\"A\")")]
    public void Subscribes(string source, string expected) =>
        Assert.Equal(expected, Eval(Setup + source + Heard));

    [Fact]
    public void Static_events() => Assert.Equal("(\"2\")", Eval(Setup
        + "(define (count n) (.Add heard (.ToString n))) "
        + "(add! Lispish.Tests.EventFixture:Shouted count) (Lispish.Tests.EventFixture:Shout 2) "
        + "(remove! Lispish.Tests.EventFixture:Shouted count) (Lispish.Tests.EventFixture:Shout 3)" + Heard));

    [Theory]
    [InlineData("add! expects (add! event handler), where an event is Type:Event or (.Event object)", "(add! f hear)")]
    [InlineData("Lispish.Tests.EventFixture has no public instance event named Nope", "(add! (.Nope f) hear)")]
    [InlineData("Lispish.Tests.EventFixture has no public static event named Nope", "(add! Lispish.Tests.EventFixture:Nope hear)")]
    [InlineData(".Said cannot be given 1", "(add! (.Said f) 1)")]
    [InlineData("remove! expects (remove! event handler), where an event is Type:Event or (.Event object)", "(remove! (.Said f))")]
    [InlineData("Said is an event; use add! or remove!", "(.Said f)")]
    public void Errors(string message, string source) => Fails(message, Setup + source);

    [Fact]
    public void Reflect_lists_events() => Assert.Equal(
        "(#<instance event Said System.EventHandler<System.String>>)",
        Eval("(reflect Lispish.Tests.EventFixture :instance :match \"Said\")"));
}
