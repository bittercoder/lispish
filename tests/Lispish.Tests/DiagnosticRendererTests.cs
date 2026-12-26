using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public class DiagnosticRendererTests
{
    private static string Render(string source, Evaluator? evaluator = null)
    {
        try
        {
            using var own = new Evaluator();
            (evaluator ?? own).EvalAll(source);
        }
        catch (Exception e) when (e is EvalException or ParseException)
        {
            return DiagnosticRenderer.Render(e);
        }

        throw new InvalidOperationException("Nothing failed");
    }

    private static string Text(string expected) => expected.ReplaceLineEndings("\n");

    [Fact]
    public void Shows_the_line_with_the_expression_underlined() =>
        Assert.Equal(Text("""
            error: Unbound symbol
              ┌─ input:2:4
              │
            2 │ (+ totl 1)
              │    ^^^^ nothing is named totl

            Did you mean total?

                (+ total 1)
            """), Render("(define total 1)\n(+ totl 1)"));

    [Fact]
    public void A_whole_call_is_underlined() =>
        Assert.Equal(Text("""
            error: Division by zero
              ┌─ input:1:4
              │
            1 │    (apply / (list 1 0)) ; no
              │    ^^^^^^^^^^^^^^^^^^^^
            """), Render("   (apply / (list 1 0)) ; no"));

    [Fact]
    public void An_expression_of_several_lines_is_bracketed() =>
        Assert.Equal(Text("""
            error: Division by zero
              ┌─ input:1:1
              │
            1 │ ╭ (apply / (list 1
            2 │ │    0))
              │ ╰──────^
            """), Render("(apply / (list 1\n   0))"));

    [Fact]
    public void A_long_expression_has_its_middle_left_out()
    {
        var shown = Render("(apply / (list 1\n" + string.Concat(Enumerable.Repeat("1\n", 20)) + "0))");
        Assert.Contains("⋮", shown);
        Assert.Contains("22 │ │ 0)", shown);
        Assert.True(shown.Split('\n').Length < 14);
    }

    [Fact]
    public void Tabs_are_expanded_and_the_underline_keeps_step() =>
        Assert.EndsWith(Text("""
            1 │     (list   nope)
              │             ^^^^ nothing is named nope
            """), Render("\t(list\tnope)"));

    [Fact]
    public void Wide_characters_take_two_columns() =>
        Assert.EndsWith(Text("""
            1 │ (list "日本😀" nope)
              │                ^^^^ nothing is named nope
            """), Render("(list \"日本😀\" nope)"));

    [Fact]
    public void A_very_long_line_is_cut_to_what_is_around_the_error()
    {
        var shown = Render("(list " + new string('1', 300) + " nope " + new string('2', 300) + ")");
        Assert.All(shown.Split('\n'), line => Assert.True(line.Length < 130));
        var lines = shown.Split('\n');
        Assert.Equal(lines[^2].IndexOf("nope", StringComparison.Ordinal), lines[^1].IndexOf('^'));
    }

    [Fact]
    public void A_parse_error_says_what_is_wrong_under_the_place() =>
        Assert.Equal(Text("""
            error: Parse error
              ┌─ input:1:1
              │
            1 │ (+ 1
              │ ^ Unterminated list, missing ')'
              │     - a ) is probably missing here
            
            Add the missing )

                (+ 1)
            """), Render("(+ 1"));

    [Fact]
    public void Text_that_is_gone_leaves_only_the_place()
    {
        using var limits = SourceStoreLimits.AsShipped();
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define (f) nope)");
        for (var i = 0; i < SourceStore.MaxEntries; i++) evaluator.EvalAll("1");
        Assert.Equal(Text("""
            error: Unbound symbol
              ┌─ line 1, column 13

            Nothing is named nope.

            Called from:

                input:1:1, calling f
            """), Render("(f)", evaluator));
    }

    [Fact]
    public void An_error_with_no_position_is_just_its_message()
    {
        Assert.Equal("error: broke", DiagnosticRenderer.Render(new EvalException("broke", default)));
        Assert.Equal("error: broke", DiagnosticRenderer.Render(new IOException("broke")));
    }

    [Fact]
    public void Every_part_of_a_diagnostic_is_laid_out()
    {
        var source = new SourceText("a.lsp", "(define o 1)\n\n\n\n\n\n\n\n\n  (+ 100 x))");
        var diagnostic = new Diagnostic("Type mismatch")
        {
            Source = source,
            Primary = new Label(new SourcePosition(10, 10), "this is an Order"),
            Secondary = [new Label(new SourcePosition(1, 9), "made here")],
            Text = "The + function adds.",
            ExpectedIntro = "It expects:",
            Expected = "Number",
            ActualIntro = "But it has:",
            Actual = "#<Order :id 1>",
            Hint = "Read a field."
        };
        Assert.Equal(Text("""
            error: Type mismatch
               ┌─ a.lsp:10:10
               │
             1 │ (define o 1)
               │         - made here
               ⋮
            10 │   (+ 100 x))
               │          ^ this is an Order

            The + function adds.

            It expects:

                Number

            But it has:

                #<Order :id 1>

            Read a field.
            """), DiagnosticRenderer.Render(diagnostic));
    }

    [Fact]
    public void Colour_is_added_only_when_asked_for()
    {
        var error = new EvalException("broke", default);
        Assert.Contains("\u001b[", DiagnosticRenderer.Render(error, color: true));
        Assert.DoesNotContain("\u001b[", DiagnosticRenderer.Render(error));
    }
}
