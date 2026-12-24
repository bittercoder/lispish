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

    [Theory]
    [InlineData("(define x 1)\n(if (> x 0)\n    then \"yes\" ; told\n    else \"no\")",
        "(define x 1)\n(if (> x 0)\n    \"yes\" ; told\n    \"no\")", Confidence.Certain)]
    [InlineData("(define x 1)\n(if true then (5))", "(define x 1)\n(if true 5)", Confidence.Certain)]
    [InlineData("(define x 1)\n(cond (= x 2) :a else :b)", "(define x 1)\n(cond (= x 2) :a true :b)", Confidence.Certain)]
    [InlineData("(define x 1)\n(cond ((= x 2) :a)\n      (else :b))",
        "(define x 1)\n(cond (= x 2) :a\n      true :b)", Confidence.Likely)]
    [InlineData("(let ((x 1)\n      (y 2)) ; both\n  (+ x y))", "(let (x 1\n      y 2) ; both\n  (+ x y))",
        Confidence.Certain)]
    [InlineData("(define (area w h) (* w h))\n(area w 2 h 3)", "(define (area w h) (* w h))\n(area 2 3)",
        Confidence.Certain)]
    [InlineData("(define (f &key width) width)\n(f width 2)", "(define (f &key width) width)\n(f :width 2)",
        Confidence.Certain)]
    [InlineData("(define (f &key width) width)\n(f :widht 2)", "(define (f &key width) width)\n(f :width 2)",
        Confidence.Likely)]
    [InlineData("(cast Type System.Int32 value 1)", "(cast System.Int32 1)", Confidence.Likely)]
    [InlineData("(defrecord name point fields (x y))", "(defrecord point (x y))", Confidence.Likely)]
    [InlineData("(define (add parameter a parameter b) (+ a b))", "(define (add a b) (+ a b))", Confidence.Likely)]
    [InlineData("(define x (5))", "(define x 5)", Confidence.Likely)]
    public void Code_of_the_wrong_shape_has_a_fix_that_runs(string source, string corrected, Confidence confidence)
    {
        var fix = Assert.Single(Fails(source).Diagnostic.Fixes);

        Assert.Equal(corrected, Applied(source, fix));
        Assert.Equal(confidence, fix.Confidence);
        using var evaluator = new Evaluator();
        evaluator.EvalAll(corrected);
    }

    [Fact]
    public void An_unknown_keyword_is_underlined_and_replaced() =>
        Assert.Equal(
            """
            error: Unknown keyword
              ┌─ input:2:4
              │
            1 │ (define (f &key width) width)
              │         -------------- f takes :width
            2 │ (f :widht 2)
              │    ^^^^^^ f has no :widht keyword

            Did you mean :width?

                (f :width 2)
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(Fails("(define (f &key width) width)\n(f :widht 2)")));

    private const string Volume =
        "(define (set-volume level)\n  (check-arg level (<= level 10) \"a number from 0 to 10\" :fix \"10\")\n  level)\n";

    [Fact]
    public void A_raised_error_offers_code_for_the_argument_it_blames()
    {
        var error = Fails(Volume + "(set-volume 11)");

        var fix = Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal((Confidence.Likely, "Replace 11 with 10"), (fix.Confidence, fix.Title));
        Assert.Equal(Volume + "(set-volume 10)", Applied(Volume + "(set-volume 11)", fix));
        Assert.EndsWith("\n    11\n\nReplace 11 with 10\n\n    (set-volume 10)", DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData(":fix 10 :confidence :certain :fix-title \"Turn it down\"", "Turn it down", Confidence.Certain)]
    [InlineData(":fix \"<level>\"", "Replace 11 with <level>", Confidence.Suggestion)]
    public void A_fix_may_be_given_its_title_and_how_sure_it_is(string options, string title, Confidence confidence)
    {
        var error = Fails("(define (f x) (raise-error \"too loud\" :blame x " + options + "))\n(f 11)");

        var fix = Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal((title, confidence), (fix.Title, fix.Confidence));
    }

    [Fact]
    public void Several_fixes_are_suggestions()
    {
        var error = Fails("(define (f x) (raise-error \"no\" :blame x :fixes (list \"1\" \"2\") :hint \"Use 1 or 2.\"))\n(f 3)");

        Assert.All(error.Diagnostic.Fixes, f => Assert.Equal(Confidence.Suggestion, f.Confidence));
        Assert.EndsWith("Use 1 or 2.\n\n    (f 1)\n    (f 2)", DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData(":fix \"1\"", "raise-error: :fix replaces the argument that :blame names, so it needs :blame")]
    [InlineData(":blame x :fix \"(oops\"", "raise-error: :fix expects one expression of code, got \"(oops\"")]
    [InlineData(":blame x :fix \"1\" :confidence :maybe", "raise-error: :confidence is :certain, :likely or :suggestion")]
    public void A_fix_that_cannot_be_offered_is_an_error_of_the_raise(string options, string message)
    {
        var error = Fails("(define (f x) (raise-error \"no\" " + options + "))\n(f 3)");

        Assert.Equal(message, error.Detail);
    }

    [Fact]
    public void A_call_with_no_expression_for_the_argument_gets_no_fix() =>
        Assert.Empty(Fails(Volume + "(apply set-volume (list 11))").Diagnostic.Fixes);

    private sealed class Misspelt : Exception, IOffersFixes
    {
        public Misspelt() : base("there is no such colour") { }

        public IEnumerable<Fix> FixesFor(SourcePosition at) =>
            Fix.Replace(at, "(paint \"red\")") is { } fix ? [fix] : [];
    }

    [Fact]
    public void An_exception_from_a_host_function_may_offer_a_fix()
    {
        using var evaluator = new Evaluator();
        evaluator.Define("paint",
            args => args[0] is StringValue { Value: "red" } ? args[0] : throw new Misspelt());

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(paint \"rde\")"));

        var fix = Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal("(paint \"red\")", Applied("(paint \"rde\")", fix));
        Assert.EndsWith("(paint \"red\")", DiagnosticRenderer.Render(error));
    }
}
