using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class DiagnosticTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static EvalException Fails(string source, Evaluator? evaluator = null)
    {
        using var own = new Evaluator();
        return Assert.Throws<EvalException>(() => (evaluator ?? own).EvalAll(source));
    }

    [Fact]
    public void An_error_without_a_richer_diagnostic_has_its_detail_and_position()
    {
        var error = Fails("(+ 1\n   nope)");
        Assert.Equal("Unbound symbol: nope (line 2, column 4)", error.Message);
        Assert.Equal("Unbound symbol", error.Diagnostic.Title);
        Assert.Equal((2, 4), (error.Diagnostic.Primary!.At.Line, error.Diagnostic.Primary.At.Column));
    }

    [Fact]
    public void A_given_diagnostic_is_kept_and_placed_at_the_error()
    {
        var error = new EvalException("short", new SourcePosition(3, 2))
        {
            Details = new Diagnostic("Type mismatch") { Primary = new Label(default, "this"), Hint = "try" }
        };
        Assert.Equal("Type mismatch", error.Diagnostic.Title);
        Assert.Equal(new Label(new SourcePosition(3, 2), "this"), error.Diagnostic.Primary);
        Assert.Equal("try", error.Diagnostic.Hint);
    }

    [Fact]
    public void A_parse_error_has_a_diagnostic()
    {
        using var own = new Evaluator();
        var error = Assert.Throws<ParseException>(() => own.EvalAll("(a"));
        Assert.Equal("Parse error", error.Diagnostic.Title);
        Assert.Equal("Unterminated list, missing ')'", error.Diagnostic.Primary!.Text);
        Assert.Equal("(a", error.Diagnostic.Source!.Text);
    }

    [Fact]
    public void The_text_of_what_was_evaluated_is_kept()
    {
        var error = Fails("(define x 1)\nnope");
        Assert.Equal("(define x 1)\nnope", SourceStore.Find(error.Position)!.Text);
    }

    [Fact]
    public void A_function_of_an_earlier_entry_keeps_its_own_text()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define (f) nope)");
        var error = Fails("(f)", evaluator);
        Assert.Equal("(define (f) nope)", SourceStore.Find(error.Position)!.Text);
    }

    [Fact]
    public void Text_that_has_been_dropped_is_not_mistaken_for_another()
    {
        using var limits = SourceStoreLimits.AsShipped();
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define (f) nope)");
        for (var i = 0; i < SourceStore.MaxEntries; i++) evaluator.EvalAll("1");
        var error = Fails("(f)", evaluator);
        Assert.Null(SourceStore.Find(error.Position));
        Assert.Equal("Unbound symbol: nope (line 1, column 13)", error.Message);
    }

    [Fact]
    public void The_text_of_a_file_is_kept()
    {
        var path = _folder.Write("a.lsp", "\n  nope");
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => own.EvalAll($"(load \"{path}\")"));
        var source = SourceStore.Find(error.Position)!;
        Assert.Equal((path, "\n  nope"), (source.Name, source.Text));
    }

    [Fact]
    public void A_file_loaded_again_after_changing_keeps_both_texts()
    {
        using var evaluator = new Evaluator();
        var path = _folder.Write("a.lsp", "(define (f) nope)");
        evaluator.EvalAll($"(load \"{path}\")");
        _folder.Write("a.lsp", "(define (g) other)");
        evaluator.EvalAll($"(load \"{path}\")");
        Assert.Equal("(define (f) nope)", SourceStore.Find(Fails("(f)", evaluator).Position)!.Text);
    }

    [Fact]
    public void A_parse_error_in_a_loaded_file_points_into_it()
    {
        var path = _folder.Write("bad.lsp", "(a\n");
        var error = Fails($"(load \"{path}\")");
        Assert.StartsWith($"Parse error in {path}: Unterminated list", error.Message);
        Assert.Equal("Parse error", error.Diagnostic.Title);
        Assert.Equal("(a\n", SourceStore.Find(error.Diagnostic.Primary!.At)!.Text);
    }
}
