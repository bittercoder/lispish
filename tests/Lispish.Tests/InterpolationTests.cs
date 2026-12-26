using Lispish;

namespace Lispish.Tests;

/// <summary>$, which is format with expressions in the braces, as C#'s $"..." has.</summary>
public class InterpolationTests
{
    private const string German = "(System.Globalization.CultureInfo:GetCultureInfo \"de-DE\")";

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("[totl]")]
    [InlineData("(count {:a totl})")]
    [InlineData("(count {totl 1})")]
    [InlineData("(count #{totl})")]
    [InlineData("(count [[1 totl]])")]
    public void AnErrorInALiteralInATemplateIsPlacedAtTheForm(string expression)
    {
        var error = Assert.Throws<EvalException>(() => Eval($"(define x 1)\n(println\n  ($ \"{{{expression}}}\"))"));

        Assert.Equal(3, error.Position.Line);
    }

    [Theory]
    [InlineData("($ \"plain\")", "\"plain\"")]
    [InlineData("($ \"\")", "\"\"")]
    [InlineData("(define Name \"sam\") ($ \"Hello {Name}\")", "\"Hello sam\"")]
    [InlineData("($ (Name \"sam\") \"Hello {Name}\")", "\"Hello sam\"")]
    [InlineData("($ (Total 1234.5) \"{Total,10:N2}|\")", "\"  1,234.50|\"")]
    [InlineData("(let (a 1 b? nil) ($ \"{a}{a,-3}|{b?}|{{a}}\"))", "\"11  ||{a}\"")]
    // each binding can use the ones before it
    [InlineData("($ (x 2) (y (* x x)) \"{x} {y}\")", "\"2 4\"")]
    [InlineData("(define (f total-due) ($ \"{total-due:N1}\")) (f 2)", "\"2.0\"")]
    [InlineData("($ \"{(+ 1 2)}\")", "\"3\"")]
    [InlineData("($ \"{3} {\\\"a}b\\\"} {:k} { (+ 1 2) }\")", "\"3 a}b :k 3\"")]
    [InlineData("($ (x 2) \"{(* x 1.5):N2}|{(str \\\"a:b,}\\\"),6}|\")", "\"3.00| a:b,}|\"")]
    [InlineData("($ \"{#\\\\}}{#\\\\:}{'(a b)}\")", "\"}:(a b)\"")]
    [InlineData("($ (x 1) \"{($ \\\"<{x}>\\\")}\")", "\"<1>\"")]
    [InlineData("($ \"{(System.Math:Max 1 2)}\")", "\"2\"")]
    [InlineData("($ \"{#\\\\a}{#\\\\space}{#\\\\x41:x}|\")", "\"a A|\"")]
    [InlineData("($ \"{'x}{`y}{'z,3}|{'w:N2}\")", "\"xy  z|w\"")]
    public void Builds(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("($ (Total 1234.5) :culture " + German + " \"{Total:N2}\")", "\"1.234,50\"")]
    [InlineData("(define x 1.5) ($ :culture " + German + " \"{x}\")", "\"1,5\"")]
    public void TakesACulture(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("($)", "$ needs a template")]
    [InlineData("(define t \"a\") ($ t)", "$: the template must be a string, got t")]
    [InlineData("($ \"{}\")", "$: expected an expression in \"{}\"")]
    [InlineData("($ \"{a b}\")", "$: expected }, a width or a format after a in \"{a b}\"")]
    [InlineData("($ \"{(f}\")", "$: in \"{(f}\": ")]
    [InlineData("($ \"{(f)\")", "$: unmatched brace in \"{(f)\"")]
    [InlineData("($ \"{a\")", "$: unmatched brace in \"{a\"")]
    [InlineData("($ \"a}\")", "$: unmatched brace in \"a}\"")]
    [InlineData("($ x \"a\")", "$: expected (name value) or :culture, got x")]
    [InlineData("($ (x) \"a\")", "$: expected (name value) or :culture, got (x)")]
    [InlineData("($ :culture \"a\")", "$: expected (name value) or :culture, got :culture")]
    [InlineData("($ (x 1) :culture \"de-DE\" \"{x}\")", "$: :culture needs a culture, got \"de-DE\"")]
    [InlineData("($ :culture nil \"a\")", "$: :culture needs a culture, got nil")]
    public void Fails(string source, string message) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Fact]
    public void AParseErrorInBracesGivesNoMisleadingPosition()
    {
        var error = Assert.Throws<EvalException>(() => Eval("($ \"{(f}\")"));
        Assert.DoesNotContain("column", error.Detail);
    }

    [Theory]
    [InlineData("(println ($ \"{(5)}\"))")]
    [InlineData("(let (a 1) ($ \"{(5)}\"))")]
    [InlineData("(println (str \"x\") ($ \"{(\\\"a\\\")}\"))")]
    [InlineData("(dotimes (i ($ \"{(5)}\")) i)")]
    public void TheCodeAroundATemplateIsNotRewrittenForAnErrorInIt(string source)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));

        Assert.DoesNotContain("Did you mean:", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void NoFixReplacesATemplateForTheCodeInIt()
    {
        using var evaluator = new Evaluator();
        var read = (List)evaluator.EvalAll("(%read-interpolation \"{a}\")");

        Assert.Null(Fix.Replace(read[1].Position, "b"));
    }
}
