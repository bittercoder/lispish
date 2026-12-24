using Lispish;

namespace Lispish.Tests;

/// <summary>(fix) in the REPL, which shows and runs the entry that failed with the error's fix made in it.</summary>
[TestClass(DisableParallelization = true)]
public sealed class ReplFixTests
{
    private const string Banner = "Lispish. Type (clear) to clear the screen, (exit) or press Ctrl+D to quit.\n";

    private static string Run(params string[] entries)
    {
        using var evaluator = new Evaluator();
        var output = new StringWriter();
        Repl.Run(new StringReader(string.Join('\n', entries) + "\n"), output, evaluator);
        return output.ToString().ReplaceLineEndings("\n");
    }

    // What the REPL wrote in answer to the last entry.
    private static string Last(params string[] entries) =>
        Run(entries).Split(Repl.Prompt)[^2];

    [Fact]
    public void An_error_with_one_fix_says_that_fix_makes_it() =>
        Assert.EndsWith("\n(fix) makes that change and runs it.\n",
            Run("(define total 1)", "(+ totl 1)").Split(Repl.Prompt)[^2]);

    [Fact]
    public void Fix_shows_the_corrected_entry_and_runs_it() =>
        Assert.Equal("    (+ total 1)\n2\n", Last("(define total 1)", "(+ totl 1)", "(fix)"));

    [Fact]
    public void Fix_puts_a_parse_error_right() =>
        Assert.Equal("    (+ 1 2)\n3\n", Last("(+ 1 2))", "(fix)"));

    [Fact]
    public void Several_fixes_are_listed_to_be_chosen_from()
    {
        var entries = new[] { "(define bat 1)", "(define cat 2)", "(+ aat 1)" };
        Assert.EndsWith("\n(fix 1) or (fix 2) makes one of these changes and runs it.\n",
            Run(entries).Split(Repl.Prompt)[^2]);
        Assert.Equal("There are 2 fixes. Choose one with (fix 1) or (fix 2):\n  1. Did you mean bat?\n  2. Did you mean cat?\n",
            Last([.. entries, "(fix)"]));
        Assert.Equal("    (+ cat 1)\n3\n", Last([.. entries, "(fix 2)"]));
    }

    [Theory]
    [InlineData("(fix 3)")]
    [InlineData("(fix 0)")]
    [InlineData("(fix x)")]
    public void A_fix_there_is_none_of_is_said(string command) =>
        Assert.Equal("There is 1 fix: write (fix).\n", Last("(define total 1)", "(+ totl 1)", command));

    [Fact]
    public void With_nothing_wrong_there_is_nothing_to_fix() =>
        Assert.Equal("There is nothing to fix: no entry has just failed.\n", Last("(+ 1 2)", "(fix)"));

    [Fact]
    public void An_error_with_no_fix_says_so() =>
        Assert.Equal("The last error has no fix to make. Its hint says what to do.\n", Last("(/ 1 0)", "(fix)"));

    [Fact]
    public void A_fix_with_a_part_to_fill_in_is_shown_and_not_run()
    {
        var shown = Last("(define (f n) (check-arg n false \"a name\" :fix \"<name>\"))", "(f 1)", "(fix)");
        Assert.Equal("That fix has a part to fill in, so type it yourself:\n\n    (f <name>)\n", shown);
    }

    [Fact]
    public void A_fix_of_an_earlier_entry_is_made_in_that_entry() =>
        Assert.Equal("    (define (f width) (+ width 1))\nf\n",
            Last("(define (f width) (+ widht 1))", "(f 2)", "(fix)"));

    [Fact]
    public void A_name_the_program_has_defined_as_fix_is_the_programs() =>
        Assert.Equal("5\n", Last("(define (fix) 5)", "(fix)"));

    // What ran before the failing form has run, and running it again would repeat what it did.
    [Fact]
    public void Fix_runs_only_from_the_form_that_failed()
    {
        var run = Run("(define n (atom 0))", "(swap! n inc) (prinln \"hi\")", "(fix)", "(deref n)").Split(Repl.Prompt);
        Assert.Equal("    (println \"hi\")\nnil\n", run[^3]); // what println writes is on the console
        Assert.Equal("1\n", run[^2]);
    }

    [Fact]
    public void A_function_defined_before_the_failing_form_is_defined_again()
    {
        var run = Run("(define n (atom 0))", "(define (f w) (+ widht 1)) (swap! n inc) (f 1)", "(define width 2)",
            "(define (g w) (+ wodth 1)) (swap! n inc) (g 1)", "(fix)").Split(Repl.Prompt);
        Assert.StartsWith("    (define (g w) (+ width 1))\n    (g 1)\n", run[^2]);
        Assert.Equal("1\n", Last("(define n (atom 0))", "(define width 2) (define (g w) (+ wodth 1)) (swap! n inc) (g 1)",
            "(fix)", "(deref n)"));
    }

    [Fact]
    public void Only_the_definition_that_is_fixed_is_run_again_from_an_earlier_entry()
    {
        var run = Run("(define n (atom 0))", "(swap! n inc) (define (f width) (+ widht 1))", "(f 2)", "(fix)", "(deref n)")
            .Split(Repl.Prompt);
        Assert.Equal("    (define (f width) (+ width 1))\nf\n", run[^3]);
        Assert.Equal("1\n", run[^2]);
    }

    [Fact]
    public void Earlier_code_that_does_more_than_define_is_shown_and_not_run()
    {
        var run = Run("(define n (atom 0))", "(define fs (list (swap! n inc) (lambda (width) (+ widht 1))))",
            "((second fs) 2)", "(fix)", "(deref n)").Split(Repl.Prompt);
        Assert.Equal("That code was entered earlier, and running it again could repeat what it does. With the fix it is:\n\n"
            + "    (define fs (list (swap! n inc) (lambda (width) (+ width 1))))\n", run[^3]);
        Assert.Equal("1\n", run[^2]);
    }
}
