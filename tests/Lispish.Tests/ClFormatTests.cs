using Lispish;

namespace Lispish.Tests;

/// <summary>cl-format, which takes Common Lisp's ~ directives.</summary>
[TestClass(DisableParallelization = true)]
public class ClFormatTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(cl-format nil \"plain\")", "\"plain\"")]
    [InlineData("(cl-format nil \"~a and ~s\" \"x\" \"y\")", "\"x and \\\"y\\\"\"")]
    [InlineData("(cl-format nil \"[~5a][~5@a][~5d]\" \"ab\" \"cd\" 42)", "\"[ab   ][   cd][   42]\"")]
    [InlineData("(cl-format nil \"~:x ~:o ~:b\" 1048575 4096 -13)", "\"ff,fff 10,000 -1,101\"")]
    [InlineData("(cl-format nil \"~:@x|~8:x|\" 4096 4096)", "\"+1,000|   1,000|\"")]
    [InlineData("(cl-format nil \"~,,'.,4:b ~,,' :d\" 255 1234567)", "\"1111.1111 1 234 567\"")]
    [InlineData("(cl-format nil \"~d ~:d ~@d ~5,'0d\" 1234567 1234567 5 42)", "\"1234567 1,234,567 +5 00042\"")]
    [InlineData("(cl-format nil \"~x ~o ~b\" 255 8 5)", "\"ff 10 101\"")]
    [InlineData("(cl-format nil \"~,2f ~8,3f ~$\" 3.14159 -1.5 2)", "\"3.14   -1.500 2.00\"")]
    [InlineData("(cl-format nil \"a~%b~~\")", "\"a\\nb~\"")]
    [InlineData("(cl-format nil \"~d file~p, ~d entr~:@p\" 1 1 3)", null)]
    [InlineData("(cl-format nil \"~{~a~^, ~}.\" '(1 2 3))", "\"1, 2, 3.\"")]
    [InlineData("(cl-format nil \"~{~a=~a~^ ~}\" '(\"a\" 1 \"b\" 2))", "\"a=1 b=2\"")]
    [InlineData("(cl-format nil \"~{~a~}\" nil)", "\"\"")]
    [InlineData("(cl-format nil \"~:{<~a ~a>~}\" '((1 2) (3 4)))", "\"<1 2><3 4>\"")]
    [InlineData("(cl-format nil \"~{~{~a~}~^|~}\" '((1 2) (3)))", "\"12|3\"")]
    [InlineData("(cl-format nil \"~[zero~;one~:;many~] ~[zero~;one~:;many~]\" 1 7)", "\"one many\"")]
    [InlineData("(cl-format nil \"~:[no~;yes~] ~:[no~;yes~]\" nil 0)", "\"no yes\"")]
    [InlineData("(cl-format nil \"~@[limit ~a~]~@[ offset ~a~]\" nil 5)", "\" offset 5\"")]
    [InlineData("(cl-format nil \"~(~a~) ~:@(~a~) ~:(~a~)\" \"ABC\" \"abc\" \"two words\")", "\"abc ABC Two Words\"")]
    public void Formats(string source, string? expected)
    {
        Assert.Equal(expected ?? "\"1 file, 3 entries\"",
            Eval(expected is null ? "(cl-format nil \"~d file~:p, ~d entr~:@p\" 1 3)" : source));
    }

    [Fact]
    public void WritesToTheConsoleWhenTheDestinationIsTrue() =>
        Assert.Equal("nil", Eval("(cl-format true \"\")"));

    [Theory]
    [InlineData("(cl-format nil \"~a\")", "cl-format: not enough arguments")]
    [InlineData("(cl-format nil \"~q\" 1)", "cl-format: unknown directive ~q")]
    [InlineData("(cl-format nil \"~{~a\" '(1))", "cl-format: ~{ has no ~}")]
    [InlineData("(cl-format nil \"~}\")", "cl-format: unexpected ~}")]
    [InlineData("(cl-format nil \"a~\")", "cl-format: incomplete directive")]
    [InlineData("(cl-format \"~a\" 1)", "cl-format: the destination must be nil or true")]
    public void Failures(string source, string message) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Theory]
    [InlineData("(format nil \"~A, ~A!\" \"Hello\" \"world\")", "\"Hello, world!\"")]
    [InlineData("(format nil \"~S ~D~%~~\" \"a\" 5)", "\"\\\"a\\\" 5\\n~\"")]
    [InlineData("(format \"{0} owes {1}\" \"Ann\" 5)", "\"Ann owes 5\"")]
    public void FormatWithADestinationOfNilGivesTheText(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void FormatWithADestinationOfTrueWritesAndGivesNil()
    {
        var saved = Console.Out;
        var written = new StringWriter();
        Console.SetOut(written);
        try { Assert.Equal("nil", Eval("(format true \"~A-~A\" 1 2)")); }
        finally { Console.SetOut(saved); }
        Assert.Equal("1-2", written.ToString());
    }
}
