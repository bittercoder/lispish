using Lispish;

namespace Lispish.Tests;

public class ComparisonTests
{
    private static string Eval(string source)
    {
        using var own = new Evaluator();
        return own.Eval(Parser.Parse(source)).ToSyntax();
    }

    [Theory]
    // chaining
    [InlineData("(= 2 2 2)", "true")]
    [InlineData("(= 2 2 3)", "false")]
    [InlineData("(< 1 2 3)", "true")]
    [InlineData("(< 1 3 2)", "false")]
    [InlineData("(< 1 1)", "false")]
    [InlineData("(> 3 2 1)", "true")]
    [InlineData("(> 3 2 2)", "false")]
    [InlineData("(<= 1 2 2)", "true")]
    [InlineData("(<= 2 1)", "false")]
    [InlineData("(>= 3 3 1)", "true")]
    [InlineData("(>= 1 3)", "false")]
    [InlineData("(/= 1 2 3)", "true")]
    [InlineData("(/= 1 2 1)", "false")] // not only neighbours
    [InlineData("(= 5)", "true")]
    [InlineData("(< 5)", "true")]
    [InlineData("(/= 5)", "true")]
    // numeric conversions, as in C#
    [InlineData("(= 1 1b 1N)", "true")]
    [InlineData("(= 1 1.0)", "true")]
    [InlineData("(= 1b 1f)", "true")]
    [InlineData("(= 1 1.0M)", "true")]
    [InlineData("(= 1b 1.00M)", "true")]
    [InlineData("(= 1.0M 1.00M)", "true")]
    [InlineData("(= 0.5f 0.5)", "true")]
    [InlineData("(= 0.1f 0.1)", "false")]
    [InlineData("(> 0.1f 0.1)", "true")]
    [InlineData("(< 1 1.5 2)", "true")]
    [InlineData("(< -2 -1.5 -1)", "true")]
    [InlineData("(< 1 1.5M 2b)", "true")]
    [InlineData("(< 1N 99999999999999999999)", "true")]
    [InlineData("(< 1 ##Inf)", "true")]
    [InlineData("(> 1 ##-Inf)", "true")]
    // ratios: exact with exact integers, as doubles against floating point
    [InlineData("(= 1/2 2/4)", "true")]
    [InlineData("(< 1/3 1/2 1)", "true")]
    [InlineData("(< 1/2 1N)", "true")]
    [InlineData("(= 1/2 0.5)", "true")]
    [InlineData("(= 1/2 0.5f)", "true")]
    [InlineData("(= 1/10 0.1)", "true")]
    [InlineData("(= 1/10 0.1f)", "false")]
    // NaN
    [InlineData("(= ##NaN ##NaN)", "false")]
    [InlineData("(/= ##NaN ##NaN)", "true")]
    [InlineData("(= 1 ##NaN)", "false")]
    [InlineData("(< 1 ##NaN)", "false")]
    [InlineData("(> ##NaN 1)", "false")]
    [InlineData("(<= ##NaN ##NaN)", "false")]
    [InlineData("(>= 1/2 ##NaN)", "false")]
    [InlineData(@"(= #\a #\a)", "true")]
    [InlineData(@"(< #\a #\b #\c)", "true")]
    [InlineData(@"(> #\a #\b)", "false")]
    [InlineData(@"(<= #\a #\a)", "true")]
    [InlineData(@"(< #\z #\😀)", "true")]
    [InlineData(@"(< #\a)", "true")]
    [InlineData("(= \"a\" \"a\")", "true")]
    [InlineData("(= \"a\" \"A\")", "false")]
    [InlineData("(/= \"a\" \"b\")", "true")]
    [InlineData("(= true true)", "true")]
    [InlineData("(= true false)", "false")]
    [InlineData("(= :a :a)", "true")]
    [InlineData("(= 'a 'a)", "true")]
    [InlineData("(= 'a 'b)", "false")]
    [InlineData("(= '(1 \"x\") '(1 \"x\"))", "true")]
    [InlineData("(= '(1) '(1.0))", "false")]
    [InlineData("(= nil nil)", "true")]
    [InlineData("(= nil 1)", "false")]
    [InlineData("(= \"a\" nil)", "false")]
    [InlineData("(/= 1 nil)", "true")]
    [InlineData("(= nil ())", "false")]
    public void Evaluates(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    // C# would round the integer to a double first; these compare the exact values instead
    [InlineData("(= 9007199254740992 9007199254740992.0)", "true")]
    [InlineData("(= 9007199254740993 9007199254740992.0)", "false")]
    [InlineData("(/= 9007199254740993 9007199254740992.0)", "true")]
    [InlineData("(> 9007199254740993 9007199254740992.0)", "true")]
    [InlineData("(< 9007199254740992.0 9007199254740993)", "true")]
    [InlineData("(= 16777217 16777216f)", "false")]
    [InlineData("(< 9223372036854775807 9223372036854775807.0)", "true")]
    [InlineData("(= -9223372036854775808 -9223372036854775808.0)", "true")]
    [InlineData("(> -9223372036854775808 -1e19)", "true")]
    [InlineData("(< 2 2.5 3)", "true")]
    [InlineData("(< -3 -2.5 -2)", "true")]
    [InlineData("(< 255b ##Inf)", "true")]
    [InlineData("(= 1b ##NaN)", "false")]
    public void IntegersCompareWithFloatingPointExactly(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    // pairs C# would not compile
    [InlineData("=", "(= 0.1M 0.1)")]
    [InlineData("<", "(< 1.5f 2M)")]
    [InlineData("=", "(= 1N 1.0)")]
    [InlineData("=", "(= 1N 1M)")]
    [InlineData("=", "(= 1/2 0.5M)")]
    // not numbers
    [InlineData("<", "(< \"a\")")]
    [InlineData("<", "(< nil 1)")]
    [InlineData("<", "(< 2 1 \"x\")")] // reported even though the answer is already false
    [InlineData("=", "(= 1 2 \"x\")")]
    [InlineData("/=", "(/= 1 1 \"x\")")]
    // different kinds of value, and kinds with no order
    [InlineData("=", "(= \"a\" 1)")]
    [InlineData("=", "(= true 1)")]
    [InlineData("=", "(= :a \"a\")")]
    [InlineData("=", @"(= #\a 97)")]
    [InlineData("=", "(= '(1) 1)")]
    [InlineData("<", "(< \"a\" \"b\")")]
    [InlineData("<", "(< true false)")]
    [InlineData("<", @"(< #\a 98)")]
    // arity
    [InlineData("=", "(=)")]
    [InlineData("<", "(<)")]
    [InlineData("/=", "(/=)")]
    public void Rejects(string op, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.StartsWith(op, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Fact]
    public void MixedNumberError_SuggestsACast()
    {
        var error = Assert.Throws<EvalException>(() => Eval("(= 0.1M 0.1)"));
        Assert.Equal("=: cannot compare 0.1M with 0.1; convert one first, e.g. with (double x) or (decimal x)", error.Detail);
    }

    [Fact]
    public void DifferentKindsError_DoesNotSuggestACast()
    {
        var error = Assert.Throws<EvalException>(() => Eval("(= \"a\" 1)"));
        Assert.Equal("=: cannot compare \"a\" with 1", error.Detail);
    }

    [Theory]
    [InlineData("(= (decimal 0.1) 0.1M)")]
    [InlineData("(= (double 0.5M) 0.5)")]
    public void CastingAllowsTheComparison(string source) => Assert.Equal("true", Eval(source));

    [Theory]
    // like object.Equals: the same type and the same value, and never an error
    [InlineData("(equals 1 1)", "true")]
    [InlineData("(equals 1 1.0)", "false")]
    [InlineData("(equals 1 1b)", "false")]
    [InlineData("(equals 1.0M 1.00M)", "true")]
    [InlineData("(equals 0.1M 0.1)", "false")]
    [InlineData("(equals 1/2 2/4)", "true")]
    [InlineData("(equals ##NaN ##NaN)", "true")]
    [InlineData("(equals \"a\" \"a\")", "true")]
    [InlineData("(equals \"a\" 1)", "false")]
    [InlineData("(equals nil nil)", "true")]
    [InlineData("(equals nil false)", "false")]
    [InlineData("(equals '(1 (2 :a)) '(1 (2 :a)))", "true")]
    [InlineData("(equals '(1) '(1b))", "false")]
    [InlineData("(equals + +)", "true")]
    [InlineData("(equals (lambda () 1) (lambda () 1))", "false")]
    public void EqualsRequiresTheSameTypeAndValue(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(equals)")]
    [InlineData("(equals 1)")]
    [InlineData("(equals 1 1 1)")]
    public void EqualsTakesTwoArguments(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal("equals takes exactly two arguments", error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(equals f g)")]
    [InlineData("(= f g)")]
    public void AFunctionEqualsItself(string comparison)
    {
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.Parse("(define f (lambda () 1))"));
        evaluator.Eval(Parser.Parse("(define g f)"));
        Assert.Equal("true", evaluator.Eval(Parser.Parse(comparison)).ToSyntax());
    }

    [Fact]
    public void TerminatingRecursion_Factorial()
    {
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.Parse("(define (fact n) (if (<= n 1) 1 (* n (fact (- n 1)))))"));
        Assert.Equal("15511210043330985984000000N", evaluator.Eval(Parser.Parse("(fact 25)")).ToSyntax());
    }
}
