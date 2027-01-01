namespace Lispish.Tests;

public sealed class TypeIdentityTests
{
    private static readonly TypeExpr Integer = new NamedType("Integer");
    private static readonly TypeExpr String = new NamedType("String");

    private static TypeExpr Record(string module) => new NamedType("Order")
        .Declaring(new(TypeDef.Record(module, "Order", () => []), []));

    private static TypeExpr Shape(string module = "") => TypeDef.Sum(module, "Shape", [],
        () => [new TypeCase("Circle", []), new TypeCase("Square", [])]).Reference("Circle");

    [Fact]
    public void RecordsOfOneNameInTwoModulesAreTwoTypes()
    {
        Assert.NotEqual(Record("m"), Record("n"));
        Assert.Equal(Record("m"), Record("m"));
        Assert.Equal(2, Assert.IsType<UnionType>(TypeSubstitution.Union(Record("m"), Record("n"))).Choices.Count);
    }

    [Fact]
    public void GenericUnionsOfOneNameInTwoModulesAreTwoTypes()
    {
        static TypeExpr Tree(string module) => TypeDef.Sum(module, "Tree", ["A"], () => []).Reference();

        Assert.NotEqual(Tree("m"), Tree("n"));
        Assert.Equal(Tree("m"), Tree("m"));
    }

    [Fact]
    public void ANameThatDeftypeGivesIsEqualToWhatItNames()
    {
        var alias = Integer.Named("Id");

        Assert.Equal(Integer, alias);
        Assert.Equal(Integer.GetHashCode(), alias.GetHashCode());
    }

    [Fact]
    public void ARecordHasTheSameFieldsWhetherItHasRunOrIsOnlyWritten()
    {
        const string Program = "(defrecord Order [(id :type Integer) note])";
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Program);
        var run = Assert.IsType<RunRecord>(evaluator.TypeInSession("Order"));
        var written = Assert.IsType<WrittenRecord>(TextTypes.Named(Program)(new Symbol("Order")));

        static IEnumerable<(string, TypeExpr)> Fields(DeclaredType record) => record.Fields.Select(f => (f.Name, f.Type));

        Assert.Equal(Fields(run), Fields(written));
    }

    [Fact]
    public void AVariableIsNotTheTypeOfItsName() => Assert.NotEqual<TypeExpr>(new TypeVariable("Integer"), Integer);

    [Fact]
    public void AnEnumIsNotTheValuesThatItLists()
    {
        var values = new ValuesType(false, new TypeValue(new KeywordValue("a")));
        var enumeration = new ValuesType(false, new TypeValue(new KeywordValue("a"))) { EnumName = "Color" };
        var other = new ValuesType(false, new TypeValue(new KeywordValue("a"))) { EnumName = "Shade" };

        Assert.NotEqual(values, enumeration);
        Assert.NotEqual(enumeration, other);
        Assert.Equal(enumeration, enumeration.Named("Hue"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheOrderOfAnAndDoesNotChangeWhatIsReported(bool reversed)
    {
        TypeExpr[] parts = [new NamedType("Seq"), new NamedType("Seq", String)];
        if (reversed) Array.Reverse(parts);

        Assert.True(Relations.Refuses(new IntersectionType(parts), new NamedType("Seq", Integer)));
    }

    [Fact]
    public void AUnionGivenOnlyByNameTakesItsCases()
    {
        Assert.Equal(Answer.Yes, Relations.Relate(Shape(), new NamedType("Shape")).Answer);
        Assert.Equal(Answer.Yes, Relations.Relate(Shape(), new DeclaredUnion("Shape", new Symbol("Shape?"))).Answer);
    }
}
