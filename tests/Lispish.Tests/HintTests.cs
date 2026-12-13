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
}
