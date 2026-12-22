namespace Lispish.Tests;

/// <summary>Errors that say which function was called wrongly, and with what.</summary>
public class ClearMessageTests
{
    private static EvalException Failure(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
    }

    [Theory]
    [InlineData("(quot 1 \"a\")", "quot: expected a number, got \"a\"")]
    [InlineData("(quot \"a\" 1)", "quot: expected a number, got \"a\"")]
    [InlineData("(rem 1 \"a\")", "rem: expected a number, got \"a\"")]
    [InlineData("(mod \"a\" 2)", "mod: expected a number, got \"a\"")]
    [InlineData("(even? \"a\")", "even?: expected a number, got \"a\"")]
    [InlineData("(odd? \"a\")", "odd?: expected a number, got \"a\"")]
    [InlineData("(count 5)", "count: expected a collection, got 5")]
    public void AnErrorNamesTheFunctionThatWasCalled(string source, string message) =>
        Assert.Equal(message, Failure(source).Detail);

    [Fact]
    public void ARestParameterGivenOneArgumentIsDescribedByTheArgument()
    {
        var error = Failure("(define (f & xs) (check-arg xs false \"a number\"))\n(f \"a\")");

        Assert.Equal("f: expected a number, got \"a\"", error.Detail);
        Assert.Equal("this is a String", error.Diagnostic.Primary?.Text);
        Assert.Equal("\"a\"", error.Diagnostic.Actual);
    }

    [Theory]
    [InlineData("(defrecord P (a)) (defmethod show ((x P)) 1) (defrecord P (a)) (show (P 2))")]
    [InlineData("(defrecord P (a)) (define old (P 1)) (defrecord P (a)) (defmethod show ((x P)) 1) (show old)")]
    public void AMethodForARedefinedRecordSaysWhichDefinitionItIsFor(string source)
    {
        var error = Failure("(defgeneric show (x)) " + source);

        Assert.StartsWith("show: no method for argument types (P)", error.Detail);
        Assert.Contains("has defined it again", error.Detail);
    }

    [Fact]
    public void AnotherRecordSimplyHasNoMethod()
    {
        var error = Failure("(defgeneric show (x)) (defrecord P (a)) (defrecord Q (a)) (defmethod show ((x P)) 1) (show (Q 2))");

        Assert.Equal("show: no method for argument types (Q)", error.Detail);
    }
}
