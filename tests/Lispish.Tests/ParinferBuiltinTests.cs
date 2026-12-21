using Lispish;

namespace Lispish.Tests;

/// <summary>Lispish code can use the modes of Parinfer that the editors use.</summary>
public class ParinferBuiltinTests
{
    private static string Eval(string source)
    {
        using var own = new Evaluator();
        return own.Eval(Parser.Parse(source)).ToSyntax();
    }

    [Theory]
    [InlineData("(parinfer-indent \"(define (f x)\\n  (* x 2\")", "\"(define (f x)\\n  (* x 2))\"")]
    [InlineData("(parinfer-indent \"(a\\n(b))\")", "\"(a)\\n(b)\"")]
    [InlineData("(parinfer-paren \"(a\\nb)\")", "\"(a\\n b)\"")]
    [InlineData("(parinfer-smart \"(a\\n  b)\" \"(a\\n    b)\")", "\"(a\\n    b)\"")]
    [InlineData("(parinfer-smart \"(a (b))\" \"(a (b c))\")", "\"(a (b c))\"")]
    [InlineData("(parinfer-next-indent \"(define (f x)\" 13)", "\"  \"")]
    [InlineData("(parinfer-next-indent \"(a (b c\" 7)", "\"     \"")]
    public void ThereIsAFunctionForEachMode(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(parinfer-indent \"(a (b\" :cursor 5)", "(\"(a (b))\" 5)")]
    [InlineData("(parinfer-paren \"(a\\nb)\" :cursor 4)", "(\"(a\\n b)\" 5)")]
    [InlineData("(parinfer-smart \"(a b)\" \"(a bc)\" :cursor 5 :previous-cursor 4)", "(\"(a bc)\" 5)")]
    public void WithACursorTheyGiveWhereItIsNow(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(parinfer-paren \"(a))\")", "parinfer-paren: unmatched-close-paren (line 1, column 4)")]
    [InlineData("(parinfer-paren \"(a\")", "parinfer-paren: unclosed-paren (line 1, column 1)")]
    [InlineData("(parinfer-indent 1)", "parinfer-indent expects (parinfer-indent text) or (parinfer-indent text :cursor position)")]
    [InlineData("(parinfer-indent \"a\" :cursor -1)", "parinfer-indent expects (parinfer-indent text) or (parinfer-indent text :cursor position)")]
    [InlineData("(parinfer-smart \"a\")", "parinfer-smart expects (parinfer-smart previous text) with the options :cursor and :previous-cursor")]
    public void ReportsMistakes(string source, string message) =>
        Assert.Equal(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);
}
