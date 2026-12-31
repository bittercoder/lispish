using Lispish;

namespace Lispish.Tests;

public class TypeRulesTests
{
    private static NamedType T(string name, params TypeExpr[] arguments) => new(name, arguments);

    private static readonly TypeExpr Strategy = new ValuesType(false,
        new TypeValue(new KeywordValue("one-for-one"), "restarts the child that ended"),
        new TypeValue(new KeywordValue("one-for-all")));

    private static SExprBase Read(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.Eval(Parser.ParseAll(code).Single());
    }

    [Fact]
    public void ATypeIsWrittenAsTheGrammarHasIt()
    {
        Assert.Equal("(List (or String nil))", T("List", new UnionType(T("String"), TypeExpr.Nil)).ToString());
        Assert.Equal("(one-of (:one-for-one \"restarts the child that ended\") :one-for-all)", Strategy.ToString());
        Assert.Equal("(Integer :min 0)", new BoundedType(T("Integer"), new Bound("min", new IntValue(0))).ToString());
        Assert.Equal("{:city String :postcode (Optional String)}",
            new ShapeType(new ShapeEntry("city", T("String")), new ShapeEntry("postcode", T("String"), true)).ToString());
        Assert.Equal("(fn [A & B] (List A))",
            new FunctionType([new TypeVariable("A")], T("List", new TypeVariable("A")), new TypeVariable("B")).ToString());
    }

    [Theory]
    [InlineData("5", "Int32", true)]
    [InlineData("5000000000", "Int32", false)]
    [InlineData("1.5", "Int32", false)]
    [InlineData("5", "Double", true)]
    [InlineData("nil", "String", false)]
    [InlineData("nil", "Object", false)]
    [InlineData("nil", "Any", true)]
    [InlineData("\"x\"", "System.IComparable", true)]
    [InlineData("100000000000000000000", "Integer", true)]
    public void AValueIsAcceptedByTheNameOfItsType(string value, string type, bool accepted) =>
        Assert.Equal(accepted, TypeRules.Accepts(Read(value), T(type)));

    [Fact]
    public void AValueIsHeldToWhatIsKnownBeyondItsCarrier()
    {
        Assert.True(TypeRules.Accepts(Read(":one-for-all"), Strategy));
        Assert.False(TypeRules.Accepts(Read(":one-4-one"), Strategy));
        Assert.False(TypeRules.Accepts(Read("-1"), new BoundedType(T("Integer"), new Bound("min", new IntValue(0)))));
        Assert.True(TypeRules.Accepts(Read("'(1 2)"), T("List", T("Integer"))));
        Assert.False(TypeRules.Accepts(Read("'(1 \"2\")"), T("List", T("Integer"))));
        Assert.True(TypeRules.Accepts(Read("{:city \"x\" :more 1}"), new ShapeType(new ShapeEntry("city", T("String")))));
        Assert.False(TypeRules.Accepts(Read("{:city 1}"), new ShapeType(new ShapeEntry("city", T("String")))));
    }

    [Theory]
    [InlineData("Int32", "Any", "Always")]
    [InlineData("Int32", "Int64", "Always")]
    [InlineData("Integer", "Int32", "Checked")]
    [InlineData("Integer", "Double", "Always")]
    [InlineData("Double", "Int32", "Never")]
    [InlineData("nil", "String", "Never")]
    [InlineData("String", "System.IComparable", "Always")]
    [InlineData("System.IComparable", "String", "Checked")]
    [InlineData("String", "Integer", "Never")]
    [InlineData("Order", "Invoice", "Checked")]
    [InlineData("String", "nil", "Never")]
    [InlineData("String", "Number", "Never")]
    [InlineData("String", "Seq", "Never")]
    [InlineData("Int32", "Number", "Always")]
    public void OneTypeFitsAnother(string from, string to, string fit) => Assert.Equal(fit, TypeRules.Between(T(from), T(to)).ToString());

    [Fact]
    public void ChoicesAndContainersFitByWhatIsInThem()
    {
        var maybe = new UnionType(T("String"), TypeExpr.Nil);
        Assert.Equal(Fit.Always, TypeRules.Between(TypeExpr.Nil, maybe));
        Assert.Equal(Fit.Checked, TypeRules.Between(maybe, T("String")));
        Assert.Equal(Fit.Always, TypeRules.Between(T("List", T("Int32")), T("Seq", T("Integer"))));
        Assert.Equal(Fit.Never, TypeRules.Between(T("List", T("String")), T("List", T("Integer"))));
        Assert.Equal(Fit.Checked, TypeRules.Between(T("Keyword"), Strategy));
        Assert.Equal(Fit.Never, TypeRules.Between(T("String"), Strategy));
    }

    [Fact]
    public void ASetOfStringsIsCarriedByString_AndATestIsNeverSkipped()
    {
        var order = new ValuesType(false, new TypeValue(new StringValue("asc")), new TypeValue(new StringValue("desc")));
        Assert.Equal(typeof(string), TypeRules.Carry(order).Carrier);
        Assert.Equal(Fit.Checked, TypeRules.Between(T("String"), order));
        var even = new WhereType(T("Integer"), new Symbol("even?"), "even");
        Assert.Equal(Fit.Checked, TypeRules.Between(new ValuesType(false, new TypeValue(new IntValue(1))), even));
        Assert.Equal(typeof(object), TypeRules.Carry(new UnionType(T("Nothing"), TypeExpr.Nil)).Carrier);
    }

    [Fact]
    public void ATypeHasADotNetTypeThatCarriesIt()
    {
        Assert.Equal((typeof(int?), true), Carried(new UnionType(T("Int32"), TypeExpr.Nil)));
        Assert.Equal((typeof(string), false), Carried(new BoundedType(T("String"), new Bound("min-length", new IntValue(1)))));
        Assert.Equal((typeof(KeywordValue), false), Carried(Strategy));

        static (System.Type, bool) Carried(TypeExpr type) =>
            TypeRules.Carry(type) is var carried ? (carried.Carrier, carried.AllowsNil) : default;
    }
}
