#if NET11_0_OR_GREATER
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

// A closed hierarchy written in C# 15, as a program would give one to Lispish.
public closed class Vehicle;
public class Car : Vehicle;
public class Bike : Vehicle;

/// <summary>
/// <c>(defclass Name (:closed) ...)</c> makes a closed class as C# 15's <c>closed class</c> is: abstract, with subclasses
/// only where it is defined. <c>match</c> then knows every case, as it does of a union.
/// </summary>
public class ClosedClassTests
{
    private const string Shapes = """
        (defclass Shape (:closed))
        (defclass Circle (:extends Shape))
        (defclass Square (:extends Shape))
        """;

    [Theory]
    [InlineData("(.IsAbstract (typeof Shape))", "true")]
    [InlineData("(.IsAbstract (typeof Circle))", "false")]
    [InlineData("(count (.GetCustomAttributes (typeof Shape) false))", "1")]
    [InlineData("(.Name (.GetType (first (.GetCustomAttributes (typeof Shape) false))))", "\"IsClosedTypeAttribute\"")]
    [InlineData("(instance? (typeof Shape) (new Circle))", "true")]
    public void ADefclassCanBeClosed(string source, string expected) => Assert.Equal(expected, Eval(Shapes + source));

    [Fact]
    public void AClosedClassCannotBeMadeItself() =>
        Assert.Contains("cannot be constructed", Assert.Throws<EvalException>(() => Eval(Shapes + "(new Shape)")).Detail);

    [Theory]
    [InlineData("(match (new Circle) (Circle c) 1 (Square s) 2)", "1")]
    [InlineData("(match (new Square) (Circle c) 1 (Square s) 2)", "2")]
    [InlineData("(match (new Square) (Shape s) 3)", "3")]
    [InlineData("(match (new Square) (Circle c) 1 :else 9)", "9")]
    public void MatchKnowsTheCasesOfAClosedClass(string source, string expected) =>
        Assert.Equal(expected, Eval(Shapes + source));

    [Fact]
    public void MatchNamesWhatAClosedClassLacks() =>
        Assert.Contains("missing Square",
            Assert.Throws<EvalException>(() => Eval(Shapes + "(match (new Circle) (Circle c) 1)")).Detail);

    [Fact]
    public void ACaseThatIsClosedItselfIsCoveredByItsOwnCases()
    {
        const string deeper = Shapes + """
            (defclass Round (:closed) (:extends Shape))
            """;
        Assert.Contains("missing Wheel",
            Assert.Throws<EvalException>(() => Eval(deeper.Replace("(defclass Circle (:extends Shape))", "") +
                "(defclass Wheel (:extends Round)) (match (new Wheel) (Square s) 1)")).Detail);
        Assert.Equal("1", Eval(deeper + "(defclass Wheel (:extends Round)) (match (new Wheel) (Wheel w) 1 (Square s) 2 (Circle c) 3)"));
    }

    [Fact]
    public void ACSharpClosedClassIsKnownToMatch()
    {
        const string car = "(new Lispish.Tests.Car)";
        Assert.Equal("1", Eval($"(match {car} (Lispish.Tests.Car c) 1 (Lispish.Tests.Bike b) 2)"));
        Assert.Contains("missing Bike", Assert.Throws<EvalException>(() => Eval($"(match {car} (Lispish.Tests.Car c) 1)")).Detail);
    }

    [Fact]
    public void ALispishClassCannotJoinAClosedClassMadeInCSharp() =>
        Assert.Contains("closed",
            Assert.Throws<EvalException>(() => Eval("(defclass Truck (:extends Lispish.Tests.Vehicle))")).Detail);

    [Fact]
    public void ClosedTakesNoArguments() =>
        Assert.Contains("(:closed)", Assert.Throws<EvalException>(() => Eval("(defclass S (:closed 1))")).Detail);
}
#endif
