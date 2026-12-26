using System.Text.RegularExpressions;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public class DiagnosticColourTests
{
    private const string Code = "(define (area width height)\n  (* width height))\n(area \"a(\")\n";

    private static Diagnostic Fail()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() =>
        {
            foreach (var expression in SourceStore.Parse(Code, null)) evaluator.Eval(expression);
        });
        return error.Diagnostic;
    }

    // What is coloured one way, in order.
    private static string[] Of(StyledText shown, string style) =>
        shown.Spans.Where(s => s.Class == style).Select(s => shown.Text.Substring(s.Start, s.Length)).ToArray();

    [Fact]
    public void TheSpansAreOfTheSameTextAsIsShownWithoutColour()
    {
        var diagnostic = Fail();

        Assert.Equal(DiagnosticRenderer.Render(diagnostic), DiagnosticRenderer.Style(diagnostic).Text);
    }

    [Fact]
    public void ThePartsOfTheFrameAreToldApart()
    {
        var shown = DiagnosticRenderer.Style(Fail());

        Assert.Equal(["error"], Of(shown, "label"));
        Assert.Equal([": Wrong number of arguments"], Of(shown, "title"));
        Assert.Contains("┌─", Of(shown, "border"));
        Assert.Contains("1 │", Of(shown, "border"));
        Assert.Contains(Of(shown, "primary"), mark => mark.StartsWith('^'));
        Assert.Contains(Of(shown, "secondary"), mark => mark.StartsWith('-'));
    }

    [Fact]
    public void TheMessageUnderAMarkIsToldApartFromTheMarkAndFromCode()
    {
        var shown = DiagnosticRenderer.Style(Fail());

        Assert.Equal(["1 argument given"], Of(shown, "primary-note"));
        Assert.Equal(["area is defined here"], Of(shown, "secondary-note"));
        Assert.DoesNotContain("1 argument given", Of(shown, "primary"));

        var coloured = DiagnosticRenderer.Render(Fail(), color: true);
        Assert.Contains("\u001b[1;38;5;226m^", coloured);
        Assert.Contains("\u001b[1;38;5;211m1 argument given", coloured);
    }

    [Fact]
    public void CodeIsHighlightedInTheSnippetAndTheSignature()
    {
        var shown = DiagnosticRenderer.Style(Fail());

        // define and area in the source, area at the call, and area in the signature
        Assert.Equal(3, Of(shown, "head").Count(name => name == "area"));
        Assert.Equal(["\"a(\""], Of(shown, "string"));
        Assert.Contains("width", Of(shown, "variable"));
        Assert.Contains("(", Of(shown, "bracket1"));
        Assert.Contains("(", Of(shown, "bracket2"));
    }

    [Fact]
    public void ProseIsNotHighlightedAsCode()
    {
        var shown = DiagnosticRenderer.Style(new Diagnostic("Bad argument")
        {
            ExpectedIntro = "Expected:", Expected = "a positive number"
        });

        Assert.Empty(Of(shown, "variable"));
    }

    [Theory]
    [InlineData("[1 2]", "number", "1")]
    [InlineData(@"\a", "string", @"\a")]
    public void AValueThatIsShownIsHighlightedAsCode(string value, string style, string part)
    {
        var shown = DiagnosticRenderer.Style(new Diagnostic("Bad argument") { ExpectedIntro = "Expected:", Expected = value });

        Assert.Contains(part, Of(shown, style));
    }

    [Fact]
    public void ColourAddsOnlyTerminalCodes()
    {
        var diagnostic = Fail();
        var coloured = DiagnosticRenderer.Render(diagnostic, color: true);

        Assert.Contains("\u001b[1;31merror\u001b[0m", coloured);
        Assert.Equal(DiagnosticRenderer.Render(diagnostic), Regex.Replace(coloured, "\u001b\\[[0-9;]*m", ""));
    }
}
