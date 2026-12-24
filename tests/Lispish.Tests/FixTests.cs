namespace Lispish.Tests;

/// <summary>
/// The fixes that errors propose: what each one edits, how sure it is, and that the corrected code shown is what the
/// edits make. ErrorCaseTests applies those of every golden case.
/// </summary>
[TestClass(DisableParallelization = true)]
public class FixTests
{
    private static EvalException Fails(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
    }

    // The source with a fix's edits made in it.
    private static string Applied(string source, Fix fix) => Fix.Apply(source, fix.Edits);

    [Fact]
    public void A_near_name_is_a_likely_fix_that_is_shown_as_corrected_code()
    {
        const string source = "(define total 1)\n(+ totl 1)";
        var error = Fails(source);

        var fix = Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal(Confidence.Likely, fix.Confidence);
        Assert.Equal("Did you mean total?", fix.Title);
        Assert.Equal("(define total 1)\n(+ total 1)", Applied(source, fix));
        Assert.Equal(
            """
            error: Unbound symbol
              ┌─ input:2:4
              │
            2 │ (+ totl 1)
              │    ^^^^ nothing is named totl

            Did you mean total?

                (+ total 1)
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void Several_near_names_are_suggestions_listed_together()
    {
        var error = Fails("(printn \"hi\")");

        Assert.Equal(3, error.Diagnostic.Fixes.Count);
        Assert.All(error.Diagnostic.Fixes, f => Assert.Equal(Confidence.Suggestion, f.Confidence));
        Assert.EndsWith(
            "Did you mean print, printf or println?\n\n    (print \"hi\")\n    (printf \"hi\")\n    (println \"hi\")",
            DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void A_name_with_nothing_near_it_has_no_fix() =>
        Assert.Empty(Fails("(zzzzqqq 1)").Diagnostic.Fixes);

    [Theory]
    [InlineData("(defrecord book (title))\n(book-titel 1)", "(defrecord book (title))\n(book-title 1)")]
    [InlineData("(require lispish.common-lisp :refer (defunn))", "(require lispish.common-lisp :refer (defun))")]
    [InlineData("(define s \"abc\")\ns.Lenght", "(define s \"abc\")\ns.Length")]
    [InlineData("(define s \"abc\")\n(.ToUper s)", "(define s \"abc\")\n(.ToUpper s)")]
    [InlineData("(new System.StringBuilder)", "(new System.Text.StringBuilder)")]
    public void Each_kind_of_near_name_has_a_fix_that_edits_only_the_name(string source, string corrected)
    {
        var fix = Fails(source).Diagnostic.Fixes[0];

        Assert.Equal(corrected, Applied(source, fix));
    }

    [Fact]
    public void A_name_a_module_exports_is_fixed_by_requiring_it()
    {
        const string source = "(require lispish.common-lisp :as cl)\n(defun f () 1)";

        var fix = Assert.Single(Fails(source).Diagnostic.Fixes);

        Assert.Equal(Confidence.Likely, fix.Confidence);
        var corrected = Applied(source, fix);
        Assert.Equal("(require lispish.common-lisp :refer (defun))\n" + source, corrected);
        using var evaluator = new Evaluator();
        evaluator.EvalAll(corrected);
    }

    [Theory]
    // Where the indentation says it was left out.
    [InlineData("(define (f x)\n  (+ x 1)\n(println (f 2))", "(define (f x)\n  (+ x 1))\n(println (f 2))")]
    [InlineData("(define (f x)\n  (+ x (* x 2)\n(println 1)", "(define (f x)\n  (+ x (* x 2)))\n(println 1)")]
    // At the end, where nothing says otherwise.
    [InlineData("(println (+ 1 2)", "(println (+ 1 2))")]
    [InlineData("(define (f x)\n  (+ x 1)))", "(define (f x)\n  (+ x 1))")]
    [InlineData("(define m {:a 1))", "(define m {:a 1})")]
    [InlineData("(define v #(1 2 3])", "(define v #(1 2 3))")]
    [InlineData("(println \"hello)", "(println \"hello\")")]
    [InlineData("(define x 1) #| note", "(define x 1) #| note |#")]
    public void A_bracket_or_quote_that_does_not_balance_has_a_fix(string source, string corrected)
    {
        var error = Assert.Throws<ParseException>(() => SourceStore.Parse(source));

        var fix = Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal(corrected, Applied(source, fix));
        Parser.ParseAll(corrected);
    }

    [Fact]
    public void A_missing_bracket_is_shown_put_in()
    {
        var error = Assert.Throws<ParseException>(() => SourceStore.Parse("(println (+ 1 2)"));

        Assert.EndsWith(
            "Add the missing )\n\n    (println (+ 1 2))",
            DiagnosticRenderer.Render(error));
    }
}
