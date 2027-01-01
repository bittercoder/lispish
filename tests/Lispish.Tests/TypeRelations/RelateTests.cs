namespace Lispish.Tests;

public sealed class RelateTests
{
    private static NamedType Named(string name, params TypeExpr[] arguments) => new(name, arguments);

    private static readonly TypeExpr Integer = Named("Integer");
    private static readonly TypeExpr String = Named("String");

    [Fact]
    public void CollectionsWithNoItemInCommonShareTheEmptyOne()
    {
        var verdict = Relations.Relate(Named("List", Integer), Named("List", String));

        Assert.Equal(Answer.Maybe, verdict.Answer);
        Assert.Equal(ReasonKind.ItemsNeverFit, verdict.Why!.Kind);
        Assert.Equal([new PathStep(0)], verdict.Why.Because!.Path);
    }

    [Fact]
    public void NoSaysWhichKeyDiffers()
    {
        var verdict = Relations.Relate(new ShapeType(new ShapeEntry("id", String)), new ShapeType(new ShapeEntry("id", Integer)));

        Assert.Equal(Answer.No, verdict.Answer);
        Assert.Equal(new KeywordValue("id"), Assert.Single(verdict.Why!.Because!.Path).Key);
    }

    [Fact]
    public void ALaterPlaceThatNeverFitsIsStillTold() =>
        Assert.True(Relations.Refuses(Named("Map", TypeExpr.Any, Named("List", Integer)),
            Named("Map", Named("Keyword"), Named("List", String))));

    [Theory]
    [InlineData("Double", "Integer", "Maybe")]
    [InlineData("Decimal", "Number", "Maybe")]
    [InlineData("Number", "String", "No")]
    [InlineData("Byte", "Int32", "Yes")]
    [InlineData("String", "Seq", "No")]
    [InlineData("System.Version", "System.Text.StringBuilder", "No")]
    // A name that nothing here has may be an interface that a program declares.
    [InlineData("Named", "Priced", "Maybe")]
    [InlineData("System.Collections.Generic.List<System.Int32>", "System.Collections.Generic.List<System.String>", "Maybe")]
    [InlineData("Vector", "System.Int32[]", "Maybe")]
    [InlineData("Keyword", "System.ConsoleKey", "Maybe")]
    public void ByName(string given, string wanted, string answer) =>
        Assert.Equal(answer, Relations.Relate(Named(given), Named(wanted)).Answer.ToString());

    [Fact]
    public void ATupleThatNeverFitsASequenceSharesNothingWithIt() =>
        Assert.Equal(Answer.No, Relations.Relate(new TupleType(Integer), Named("Seq", String)).Answer);

    [Fact]
    public void AValueThatMayBeNilSaysSo()
    {
        var verdict = Relations.Relate(new UnionType(String, TypeExpr.Nil), String);

        Assert.Equal(ReasonKind.MayBeNil, verdict.Why!.Kind);
    }
}
