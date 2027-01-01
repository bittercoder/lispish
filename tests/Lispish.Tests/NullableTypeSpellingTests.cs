namespace Lispish.Tests;

public class NullableTypeSpellingTests
{
    private static string Run(string source)
    {
        using var own = new Evaluator();
        return own.EvalAll(source)[^1].ToSyntax();
    }

    [Theory]
    [InlineData("Int32?")]
    [InlineData("Nullable<Int32>")]
    [InlineData("System.Nullable<System.Int32>")]
    public void A_parameter_of_a_nullable_type_takes_nil_and_the_value(string type) =>
        Assert.Equal("(nil 3)", Run($"(defn f [(x :type {type})] x)\n(list (f nil) (f 3))"));

    [Theory]
    [InlineData("Int32?")]
    [InlineData("Nullable<Int32>")]
    [InlineData("String?")]
    public void A_member_of_a_nullable_type_gives_nil(string type) =>
        Assert.Equal("nil", Run($"(defclass A (method F [this] {type} nil))\n(.F (new A))"));

    [Fact]
    public void A_nullable_type_still_refuses_another_value()
    {
        var error = Assert.Throws<EvalException>(() => Run("(defn f [(x :type Int32?)] x)\n(f \"s\")"));
        Assert.StartsWith("f: x must be", error.Detail);
    }
}
