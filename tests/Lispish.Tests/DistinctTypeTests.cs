namespace Lispish.Tests;

public class DistinctTypeTests
{
    private const string Lengths = "(deftype Meters :distinct Double)\n(deftype Feet :distinct Double)\n";

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(:value (Meters 1.5))", "1.5")]
    [InlineData("(Meters? (Meters 1.5))", "true")]
    [InlineData("(Meters? (Feet 1.5))", "false")]
    [InlineData("(Meters? 1.5)", "false")]
    [InlineData("(= (Meters 1.5) (Meters 1.5))", "true")]
    [InlineData("(defn f [(x :type Meters)] (:value x)) (f (Meters 2.5))", "2.5")]
    public void ADistinctTypeIsAValueOfItsOwn(string source, string expected) =>
        Assert.Equal(expected, Run(Lengths + source));

    [Theory]
    [InlineData("(defn f [(x :type Feet)] x) (f (Meters 1.0))")]
    [InlineData("(defn f [(x :type Meters)] x) (f 1.0)")]
    [InlineData("(Meters \"far\")")]
    [InlineData("(+ (Meters 1.0) 1.0)")]
    [InlineData("(= (Meters 1.0) (Feet 1.0))")]
    public void OneDoesNotPassAsAnother(string source) => Assert.Throws<EvalException>(() => Run(Lengths + source));

    [Fact]
    public void TheBaseTypeIsChecked()
    {
        const string Port = "(deftype Port \"A TCP port.\" :distinct (Integer :min 1 :max 65535))\n";
        Assert.Equal("80", Run(Port + "(:value (Port 80))"));
        var error = Assert.Throws<EvalException>(() => Run(Port + "(Port 0)"));
        Assert.StartsWith("Port: value must be", error.Message);
    }

    [Fact]
    public void DotNetSeesARecordStruct()
    {
        Assert.Equal("true", Run(Lengths + "(.IsValueType (.GetType (Meters 1.0)))"));
        Assert.Equal("\"System.Double\"", Run(Lengths + "(str (.PropertyType (.GetProperty (.GetType (Meters 1.0)) \"Value\")))"));
    }

    [Fact]
    public void WithoutDistinctADeftypeIsStillAnAlias() =>
        Assert.Equal("1.5", Run("(deftype Meters Double) (defn f [(x :type Meters)] x) (f 1.5)"));
}
