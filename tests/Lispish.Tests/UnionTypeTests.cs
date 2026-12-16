#if NET11_0_OR_GREATER
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public record class Cat(string Name);
public record class Dog(string Name);

// A union written in C# 15, as a program would give one to Lispish.
public union Pet(Cat, Dog);

/// <summary>
/// <c>(defunion Name Type...)</c> makes a .NET 11 union type of existing types, as C# 15's <c>union</c> does, and
/// <c>union-value</c> and <c>typeof</c> are what <c>match</c> is built on.
/// </summary>
public class UnionTypeTests
{
    private const string Cat = "Lispish.Tests.Cat", Dog = "Lispish.Tests.Dog", Pet = "Lispish.Tests.Pet";
    private const string Text = "(defunion IntOrText System.Int64 System.String) ";

    [Theory]
    [InlineData("(.Name (typeof System.String))", "\"String\"")]
    [InlineData("(.Name (typeof string))", "\"String\"")]
    [InlineData("(.Name (typeof long))", "\"Int64\"")]
    [InlineData("(.Name (typeof System.Collections.Generic.List<int>))", "\"List`1\"")]
    public void TypeofGivesTheType(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void TypeofNeedsAKnownType() =>
        Assert.Contains("NoSuchType", Assert.Throws<EvalException>(() => Eval("(typeof NoSuchType)")).Detail);

    [Theory]
    [InlineData("(union-value 7)", "7")]
    [InlineData("(union-value nil)", "nil")]
    [InlineData("(union-value \"a\")", "\"a\"")]
    [InlineData($"(.Name (union-value (new {Pet} (new {Cat} \"Tom\"))))", "\"Tom\"")] // a union made in C#
    [InlineData($"(.Name (union-value (new {Pet} (new {Dog} \"Rex\"))))", "\"Rex\"")]
    public void UnionValueGivesTheContentsOfAUnionAndAnythingElseAsItIs(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void DefunionOverTypesGivesTheUnionsName() =>
        Assert.Equal("IntOrText", Eval("(defunion IntOrText System.Int64 System.String)"));

    [Theory]
    [InlineData("(.Value (new IntOrText \"a\"))", "\"a\"")]
    [InlineData("(.Value (new IntOrText 5))", "5")]
    [InlineData("(union-value (new IntOrText 5))", "5")]
    [InlineData("(nil? (as System.Runtime.CompilerServices.IUnion (new IntOrText 5)))", "false")]
    [InlineData("(count (.GetCustomAttributes (.GetType (new IntOrText 5)) false))", "1")]
    [InlineData("(.StartsWith (.Name (typeof IntOrText)) \"IntOrText\")", "true")]
    public void TheUnionIsADotNetUnionType(string source, string expected) => Assert.Equal(expected, Eval(Text + source));

    [Fact]
    public void ACaseCanBeAnyTypeAndItsValueComesBackAsItWasMade() =>
        Assert.Equal("\"Rex\"", Eval($"(defunion Named {Cat} {Dog}) (.Name (union-value (new Named (new {Dog} \"Rex\"))))"));

    [Fact]
    public void ACSharpCodeCanUseWhatLispishMade()
    {
        var evaluator = new Evaluator();
        foreach (var form in Parser.ParseAll($"(defunion Named {Cat} {Dog})")) evaluator.Eval(form);
        var type = Evaluator.DefinedAssemblies().SelectMany(a => a.GetTypes()).Last(t => t.Name.StartsWith("Named"));
        var union = Activator.CreateInstance(type, new Dog("Rex"));
        Assert.True(union is System.Runtime.CompilerServices.IUnion { Value: Dog { Name: "Rex" } });
    }

    [Theory]
    [InlineData("(defunion U System.Int64 (b x))", "defunion: cannot mix cases with fields and .NET types")]
    [InlineData("(defunion U System.String System.String)", "defunion: duplicate case type: System.String")]
    [InlineData("(defunion 1 System.String)", "defunion: expected a symbol to name the union, got 1")]
    [InlineData("(defunion U)", "defunion: U needs at least one case")]
    public void DefunionOverTypesChecksWhatItIsGiven(string source, string message) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Fact]
    public void AnUnknownCaseTypeIsAnError() =>
        Assert.Contains("NoSuchType", Assert.Throws<EvalException>(() => Eval("(defunion U NoSuchType)")).Detail);
}
#endif
