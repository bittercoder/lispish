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
    [InlineData("5", "Decimal", true)]
    [InlineData("\\a", "Decimal", false)]
    [InlineData("\\a", "System.Int128", false)]
    [InlineData("\\a", "Char", true)]
    [InlineData("nil", "String", false)]
    [InlineData("nil", "Object", false)]
    [InlineData("nil", "Any", true)]
    [InlineData("\"x\"", "System.IComparable", true)]
    [InlineData("100000000000000000000", "Integer", true)]
    public void AValueIsAcceptedByTheNameOfItsType(string value, string type, bool accepted) =>
        Assert.Equal(accepted, Admit.Accepts(Read(value), T(type)));

    [Fact]
    public void AValueIsHeldToWhatIsKnownBeyondItsCarrier()
    {
        Assert.True(Admit.Accepts(Read(":one-for-all"), Strategy));
        Assert.False(Admit.Accepts(Read(":one-4-one"), Strategy));
        Assert.False(Admit.Accepts(Read("-1"), new BoundedType(T("Integer"), new Bound("min", new IntValue(0)))));
        Assert.True(Admit.Accepts(Read("'(1 2)"), T("List", T("Integer"))));
        Assert.False(Admit.Accepts(Read("'(1 \"2\")"), T("List", T("Integer"))));
        Assert.True(Admit.Accepts(Read("{:city \"x\" :more 1}"), new ShapeType(new ShapeEntry("city", T("String")))));
        Assert.False(Admit.Accepts(Read("{:city 1}"), new ShapeType(new ShapeEntry("city", T("String")))));
    }

    [Theory]
    [InlineData("Int32", "Any", "Yes")]
    [InlineData("Int32", "Int64", "Yes")]
    [InlineData("Integer", "Int32", "Maybe")]
    [InlineData("Integer", "Double", "Yes")]
    [InlineData("Double", "Int32", "Maybe")]
    [InlineData("nil", "String", "No")]
    [InlineData("String", "System.IComparable", "Yes")]
    [InlineData("System.IComparable", "String", "Maybe")]
    [InlineData("String", "Integer", "No")]
    [InlineData("Order", "Invoice", "Maybe")]
    [InlineData("String", "nil", "No")]
    [InlineData("String", "Number", "No")]
    [InlineData("String", "Seq", "No")]
    [InlineData("Int32", "Number", "Yes")]
    [InlineData("Decimal", "Number", "Yes")]
    public void OneTypeFitsAnother(string from, string to, string answer) => Assert.Equal(answer, Relations.Relate(T(from), T(to)).Answer.ToString());

    [Fact]
    public void ChoicesAndContainersFitByWhatIsInThem()
    {
        var maybe = new UnionType(T("String"), TypeExpr.Nil);
        Assert.Equal(Answer.Yes, Relations.Relate(TypeExpr.Nil, maybe).Answer);
        Assert.Equal(Answer.Maybe, Relations.Relate(maybe, T("String")).Answer);
        Assert.Equal(Answer.Yes, Relations.Relate(T("List", T("Int32")), T("Seq", T("Integer"))).Answer);
        Assert.True(Relations.Refuses(T("List", T("String")), T("List", T("Integer"))));
        Assert.Equal(Answer.Maybe, Relations.Relate(T("Keyword"), Strategy).Answer);
        Assert.Equal(Answer.No, Relations.Relate(T("String"), Strategy).Answer);
    }

    [Fact]
    public void ASetOfStringsIsCarriedByString_AndATestIsNeverSkipped()
    {
        var order = new ValuesType(false, new TypeValue(new StringValue("asc")), new TypeValue(new StringValue("desc")));
        Assert.Equal(typeof(string), TypeRules.Carry(order).Carrier);
        Assert.Equal(Answer.Maybe, Relations.Relate(T("String"), order).Answer);
        var even = new WhereType(T("Integer"), new Symbol("even?"), "even");
        Assert.Equal(Answer.Maybe, Relations.Relate(new ValuesType(false, new TypeValue(new IntValue(1))), even).Answer);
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
