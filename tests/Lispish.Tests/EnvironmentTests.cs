using Lispish;

namespace Lispish.Tests;

public class EnvironmentTests
{
    private static IntValue N(long n) => new(n);

    private static long Lookup(Environment env, string name) =>
        env.TryLookup(name, out var value) ? ((IntValue)value).Value : throw new Xunit.Sdk.XunitException($"{name} is unbound");

    [Fact]
    public void AnUnboundNameIsNotFound() => Assert.False(new Environment().TryLookup("x", out _));

    [Fact]
    public void ADefinedNameIsFound()
    {
        var env = new Environment();
        env.Define("x", N(1));
        Assert.Equal(1, Lookup(env, "x"));
    }

    [Fact]
    public void RedefiningANameReplacesItsValueInTheSameScope()
    {
        var env = new Environment();
        env.Define("x", N(1));
        env.Define("x", N(2));
        Assert.Equal(2, Lookup(env, "x"));
    }

    [Fact]
    public void ANameIsFoundInAnEnclosingScope()
    {
        var outer = new Environment();
        outer.Define("x", N(1));
        Assert.Equal(1, Lookup(new Environment(new Environment(outer)), "x"));
    }

    [Fact]
    public void AnInnerBindingShadowsAnOuterOneWithoutChangingIt()
    {
        var outer = new Environment();
        outer.Define("x", N(1));
        var inner = new Environment(outer);
        inner.Define("x", N(2));
        Assert.Equal(2, Lookup(inner, "x"));
        Assert.Equal(1, Lookup(outer, "x"));
    }

    [Fact]
    public void DefiningInAnInnerScopeDoesNotLeakOut()
    {
        var outer = new Environment();
        new Environment(outer).Define("x", N(1));
        Assert.False(outer.TryLookup("x", out _));
    }

    [Fact]
    public void NamesAreMatchedByContentNotReference()
    {
        var env = new Environment();
        env.Define(new string(['a', 'b', 'c']), N(7));
        Assert.Equal(7, Lookup(env, new string(['a', 'b', 'c'])));
    }

    [Fact]
    public void ManyBindingsInOneScopeAreAllFound()
    {
        var env = new Environment();
        for (var i = 0; i < 200; i++) env.Define($"v{i}", N(i));
        for (var i = 0; i < 200; i++) Assert.Equal(i, Lookup(env, $"v{i}"));
        env.Define("v150", N(-1)); // rebinding after growing
        Assert.Equal(-1, Lookup(env, "v150"));
        Assert.False(env.TryLookup("v200", out _));
    }

    [Fact]
    public void ADefinedNameCanShadowAnotherDefinedLater()
    {
        // A name looked up before it is defined in an inner scope finds the outer one, and the inner one afterwards.
        var outer = new Environment();
        outer.Define("x", N(1));
        var inner = new Environment(outer);
        Assert.Equal(1, Lookup(inner, "x"));
        inner.Define("x", N(2));
        Assert.Equal(2, Lookup(inner, "x"));
    }
}
