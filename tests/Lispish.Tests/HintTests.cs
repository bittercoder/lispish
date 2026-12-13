using Lispish;

namespace Lispish.Tests;

public sealed class HintTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static EvalException Fails(string source, Evaluator? evaluator = null) =>
        Assert.Throws<EvalException>(() => (evaluator ?? new Evaluator()).EvalAll(source));

    private static Diagnostic Explains(string source) => Fails(source).Diagnostic;

    [Fact]
    public void An_unbound_symbol_suggests_a_similar_name()
    {
        var error = Fails("(define total 1)\n(+ totl 1)");
        Assert.Equal("Unbound symbol: totl (line 2, column 4)", error.Message);
        Assert.Equal(
            """
            error: Unbound symbol
              ┌─ input:2:4
              │
            2 │ (+ totl 1)
              │    ^^^^ nothing is named totl

            Did you mean total?
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("(frist (list))", "Did you mean first?")]
    [InlineData("(let (count 1) cuont)", "Did you mean count?")]
    [InlineData("(define Total 1) total", "Did you mean Total?")]
    [InlineData("(flter first (list))", "Did you mean filter?")]
    [InlineData("zzqqy", null)]
    [InlineData("(q)", null)]
    [InlineData("(map if (list))", "if is a special form, so it has no value of its own. Wrap it in a lambda.")]
    [InlineData("(defrecord Order (id total)) (Order-totl (Order 1 2))",
        "The record Order has no field totl. Its fields are id and total. Did you mean Order-total?")]
    [InlineData("(defrecord Order (id total)) (Order-price (Order 1 2))",
        "The record Order has no field price. Its fields are id and total.")]
    public void An_unbound_symbol_has_a_hint_where_there_is_something_to_say(string source, string? hint) =>
        Assert.Equal(hint, Explains(source).Hint);

    [Fact]
    public void An_unbound_symbol_with_no_position_still_says_its_name()
    {
        var error = Assert.Throws<EvalException>(() => new Evaluator().Eval(new Symbol("nope")));
        Assert.Contains("nothing is named nope", DiagnosticRenderer.Render(error), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_suggestion_is_the_same_each_time_it_is_asked_for()
    {
        var error = Fails("lenght");
        Assert.Same(error.Diagnostic, error.Diagnostic);
    }

    [Fact]
    public void A_name_that_a_loaded_module_exports_says_how_to_require_it()
    {
        var evaluator = new Evaluator();
        var path = _folder.Write("strings.lsp", "(module strings (export shout))\n(define (shout s) s)");
        evaluator.EvalAll($"(require \"{path}\")");
        var hint = Fails("(shout \"a\")", evaluator).Diagnostic.Hint;
        Assert.Equal($"The module strings exports shout: (require \"{path}\" :refer (shout))", hint);
        Assert.Equal($"The module strings exports shout: (require \"{path}\" :as strings)",
            Fails("(strings/shout \"a\")", evaluator).Diagnostic.Hint);
    }

    [Theory]
    [InlineData("(s/shut 1)", "Did you mean s/shout?")]
    [InlineData("(s/zzz 1)", "The module strings exports shout.")]
    public void A_name_a_module_does_not_export_lists_what_it_does(string use, string hint)
    {
        var path = _folder.Write("strings.lsp", "(module strings (export shout))\n(define (shout s) s)");
        Assert.Equal(hint, Explains($"(require \"{path}\" :as s)\n{use}").Hint);
    }

    [Fact]
    public void Referring_to_what_a_module_does_not_export_suggests_what_it_does()
    {
        var path = _folder.Write("strings.lsp", "(module strings (export shout))\n(define (shout s) s)");
        Assert.Equal("Did you mean shout?", Explains($"(require \"{path}\" :refer (shot))").Hint);
    }

    [Fact]
    public void An_unknown_dotnet_type_suggests_its_full_name() =>
        Assert.Equal("Did you mean System.Text.StringBuilder?", Explains("(new StringBuilder)").Hint);

    [Fact]
    public void The_wrong_number_of_arguments_shows_the_signature_and_the_definition()
    {
        var error = Fails("(define (add a b)\n  (+ a b))\n(add 1)");
        Assert.Equal("The function add takes 2 argument(s) but was given 1 (line 3, column 1)", error.Message);
        Assert.Equal(
            """
            error: Wrong number of arguments
              ┌─ input:3:1
              │
            1 │ (define (add a b)
              │         --------- add is defined here
              ⋮
            3 │ (add 1)
              │ ^^^^^^^ 1 argument given

            The function add takes 2 arguments:

                (add a b)
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("(define (f a & more) 1) (f)", "The function f takes at least 1 argument:", "(f a & more)")]
    [InlineData("(define g (lambda (x) x)) (g 1 2)", "The function g takes 1 argument:", "(g x)")]
    [InlineData("((lambda () 1) 2)", "This function takes no arguments:", "(lambda () ...)")]
    [InlineData("(defmacro m (a b) a) (m 1)", "The macro m takes 2 arguments:", "(m a b)")]
    [InlineData("(defgeneric area (shape)) (area 1 2)", "The function area takes 1 argument:", "(area shape)")]
    [InlineData("(defprotocol P (go (self x))) (go 1)", "The function go takes 2 arguments:", "(go self x)")]
    [InlineData("(defrecord Order (id total)) (Order 1)", "The record Order takes 2 arguments:", "(Order id total)")]
    public void The_wrong_number_of_arguments_shows_what_is_taken(string source, string text, string signature)
    {
        var diagnostic = Explains(source);
        Assert.Equal("Wrong number of arguments", diagnostic.Title);
        Assert.Equal((text, signature), (diagnostic.ExpectedIntro, diagnostic.Expected));
        Assert.True(Assert.Single(diagnostic.Secondary).At.IsKnown);
    }

    [Fact]
    public void An_async_call_with_the_wrong_number_of_arguments_is_explained_too() =>
        Assert.Equal("Wrong number of arguments",
            Explains("(define f (async-lambda (a) a)) (await (f))").Title);
}
