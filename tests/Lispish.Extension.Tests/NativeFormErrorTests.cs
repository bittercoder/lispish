namespace Lispish.Extension.Tests;

/// <summary>What a program's author sees when a native form is written wrongly, or given what it cannot use.</summary>
public class NativeFormErrorTests
{
    private const string Written = "for-range is written:\n\n    " +
        "(for-range (name from to) [:by step] body... (until test) (then result...))\n\n" +
        "For example: (for-range (i 0 10) (print i))";

    private static EvalException Failing(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
    }

    // The line under the source, and what is underlined.
    private static (string Under, string Label) Marked(EvalException error)
    {
        var lines = DiagnosticRenderer.Render(error).Split('\n');
        var at = Array.FindIndex(lines, l => l.Contains('^'));
        var source = lines[at - 1];
        var (start, length) = (lines[at].IndexOf('^'), lines[at].Count(c => c == '^'));
        return (source.Substring(start, length), lines[at][(start + length + 1)..]);
    }

    [Theory]
    [InlineData("(for-range)", "Missing part", "(for-range)", "(name from to) is missing from for-range")]
    [InlineData("(for-range i 0 3)", "Wrong part", "i", "this is not a list, as (name from to) is")]
    [InlineData("(for-range (i 0) i)", "Missing part", "(i 0)", "to is missing from the range")]
    [InlineData("(for-range () i)", "Missing part", "()", "name is missing from the range")]
    [InlineData("(for-range (i 0 3 4) i)", "Too many parts", "4", "this is one more than the range takes")]
    [InlineData("(for-range (5 0 3) i)", "Wrong part", "5", "this is not a name")]
    [InlineData("(for-range (i 0 3) :by)", "Missing part", ":by", "nothing is written after this")]
    [InlineData("(for-range (i 0 3) :by 1 :by 2)", "Too many parts", ":by", ":by is already given")]
    [InlineData("(for-range (i 0 3) (then i) (then i))", "Too many parts", "(then i)", "for-range takes one then clause")]
    [InlineData("(for-range (i 0 3) (then))", "Missing part", "(then)", "result is missing from then")]
    [InlineData("(for-range (i 0 3) (until))", "Missing part", "(until)", "test is missing from until")]
    [InlineData("(for-range (i 0 3) (until 1 2))", "Too many parts", "2", "this is one more than until takes")]
    public void ItIsReportedAtTheWrongPart(string source, string title, string under, string label)
    {
        var error = Failing(source);
        Assert.Equal(title, error.Diagnostic.Title);
        Assert.Equal((under, label), Marked(error));
        Assert.EndsWith(Written, DiagnosticRenderer.Render(error));
        Assert.StartsWith("for-range: ", error.Detail);
    }

    [Fact]
    public void AMisspelledOptionIsSuggested()
    {
        var error = Failing("(for-range (i 0 3) :byy 2 i)");
        Assert.Equal((":byy", "for-range has no :byy option"), Marked(error));
        Assert.Equal("for-range: unknown option :byy (line 1, column 20)", error.Message);
        Assert.Equal("Did you mean :by?", error.Diagnostic.Hint);
    }

    [Fact]
    public void AValueOfTheWrongTypeIsUnderlinedWithWhatTheFormExpects()
    {
        var error = Failing("(define (f n)\n  (for-range (i 0 n) i))\n(f \"a\")");
        Assert.Equal(
            """
            error: Type mismatch
              ┌─ input:2:19
              │
            2 │   (for-range (i 0 n) i))
              │                   ^ this is a String

            The for-range form expects this argument to be of this type:

                Integer

            But this argument has this value:

                "a"

            A range counts in whole numbers, as in (for-range (i 0 10) ...).

            Called from:

                input:3:1, calling f
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
        Assert.Equal("for-range: expected Integer for to, got \"a\"", error.Detail);
    }

    [Fact]
    public void TheFormSaysInItsOwnWordsWhatItCannotUse()
    {
        var error = Failing("(for-range (i 0 3) :by 0 i)");
        Assert.Equal(("0", "this is 0"), Marked(error));
        Assert.Equal("for-range: the step cannot be 0 (line 1, column 24)", error.Message);
        Assert.Equal("Give :by a step that moves toward the end, such as 1 or -1.", error.Diagnostic.Hint);
    }

    [Fact]
    public void AProgramCanCatchAnErrorOfTheForm()
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        Assert.Equal("\"for-range: the step cannot be 0\"", evaluator.EvalAll(
            "(try (for-range (i 0 3) :by 0 i) (catch System.Exception e (.Detail e)))").ToSyntax());
    }
}
