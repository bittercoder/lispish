namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public class ParseDiagnosticTests
{
    private static string Render(string source)
    {
        using var own = new Evaluator();
        return DiagnosticRenderer.Render(
        Assert.Throws<ParseException>(() => own.EvalAll(source)));
    }

    private static string Text(string text) => text.ReplaceLineEndings("\n");

    [Fact]
    public void An_unterminated_list_marks_its_opening_and_the_end() =>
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
    public void Indentation_says_where_the_closing_bracket_was_meant_to_be() =>
        Assert.Equal(Text("""
            error: Parse error
              ┌─ input:1:1
              │
            1 │ (define (f x)
              │ ^ Unterminated list, missing ')'
              ⋮
            3 │   (g (h x) ; note
              │           - a ) is probably missing here

            Line 4 is indented as if the list opened on line 3 had been closed.

                (define (f x)
                  (+ x 1)
                  (g (h x)) ; note
            """), Render("(define (f x)\n  (+ x 1)\n  (g (h x) ; note\n  x)\n"));

    [Fact]
    public void A_new_top_level_form_shows_that_the_one_before_was_not_closed()
    {
        var shown = Render("(define (f x)\n  (+ x 1)\n\n(f 2)\n");
        Assert.Contains("2 │   (+ x 1)\n  │          - a ) is probably missing here", shown);
        Assert.Contains("Line 4 is indented as if the list opened on line 1 had been closed.", shown);
    }

    [Theory]
    [InlineData("(list \"(\n)\" #\\( ; (\n  #| ( |# 2")]
    [InlineData("(foo\n  a\n  )\n(bar")]
    public void Brackets_that_are_not_code_and_closers_on_their_own_lines_are_passed_over(string source) =>
        Assert.DoesNotContain("is indented as if", Render(source));

    [Fact]
    public void An_unexpected_closing_bracket_shows_the_form_that_was_already_complete() =>
        Assert.Equal(Text("""
            error: Parse error
              ┌─ input:1:8
              │
            1 │ (+ 1 2))
              │ ------- this form is already complete
              │        ^ Unexpected ')'

            Remove the extra )

                (+ 1 2)
            """), Render("(+ 1 2))"));

    [Fact]
    public void Indentation_says_which_closing_bracket_is_one_too_many()
    {
        var shown = Render("(a\n  (b))\n  (c))\n");
        Assert.Contains("2 │   (b))\n  │      - this ) may be one too many", shown);
        Assert.Contains("Line 3 is indented as if the list opened on line 1 were still open.", shown);
    }

    [Fact]
    public void What_follows_an_unexpected_closing_bracket_can_show_the_list_closed_too_soon() =>
        Assert.Contains("Line 3 is indented as if the list opened on line 1 were still open.",
            Render("(a\n  (b)))\n  (c))\n"));

    [Fact]
    public void An_unterminated_string_marks_where_it_opens() =>
        Assert.Equal(Text("""
            error: Parse error
              ┌─ input:1:8
              │
            1 │ (print "abc\")
              │        ^ Unterminated string

            The \" near the end is a quote inside the string, so it does not end it.
            """), Render("(print \"abc\\\")"));

    [Fact]
    public void An_earlier_string_over_several_lines_may_be_the_one_not_closed()
    {
        var shown = Render("(print \"abc)\n(print \"def\")");
        Assert.Contains("- this string runs over lines; is its closing quote missing?", shown);
    }

    [Fact]
    public void An_unterminated_comment_marks_where_it_opens()
    {
        var shown = Render("1 #| a #| b |#");
        Assert.Contains("  │   ^^ Unterminated block comment", shown);
        Assert.Contains("Block comments nest, so each #| needs a |# of its own.", shown);
    }

    [Theory]
    [InlineData("(a 1/0)", "   ^^^ Division by zero in ratio", "second number cannot be 0")]
    [InlineData("(a 99r1)", "   ^^^^ Radix 99", "from 2 to 36")]
    [InlineData("(a 2r102)", "   ^^^^^ Invalid digit '2'", "The digits of radix 2 are 0 and 1.")]
    [InlineData("(a 0xfg)", "   ^^^^ Invalid digit 'g'", "The digits of radix 16 are 0-9 and a-f.")]
    [InlineData("(a 300b)", "   ^^^^ Byte '300b'", "A byte is from 0 to 255")]
    [InlineData("(a ##inf)", "   ^^^^^ Unknown symbolic value", "##Inf, ##-Inf and ##NaN")]
    [InlineData("(a #\\spac)", "   ^^^^^^ Unknown character name", "#\\space")]
    [InlineData("(a #\\u{1F600})", "   ^^^^^^^^^^ Unknown character name", "#\\x1F600")]
    [InlineData("(a \"x\\qy\")", "     ^^ Unknown escape sequence", "Write \\\\ for a backslash")]
    [InlineData("(a \"x\\u12\")", "     ^^ Invalid \\u escape", null)]
    [InlineData("(a :)", "   ^ A keyword needs a name", null)]
    [InlineData("(a b:)", "   ^^ Invalid package-qualified", null)]
    [InlineData("(a ')", "   ^ Expected an expression after 'quote'", null)]
    public void A_bad_literal_is_underlined_whole(string source, string marks, string? hint)
    {
        var shown = Render(source);
        Assert.Contains("  │ " + marks, shown);
        if (hint is not null) Assert.Contains(hint, shown);
    }

    [Fact]
    public void A_loaded_file_has_the_same_help()
    {
        var folder = new ScriptFolder();
        var path = folder.Write("bad.lsp", "#!/usr/bin/env lispish\n(a\n  (b)\n(c)\n");
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => own.EvalAll($"(load \"{path}\")"));
        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("bad.lsp:2:1", shown);
        Assert.Contains("3 │   (b)\n  │      - a ) is probably missing here", shown);
    }
}
