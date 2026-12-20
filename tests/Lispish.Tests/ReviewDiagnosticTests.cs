using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class ReviewDiagnosticTests
{
    private static EvalException Fails(string source)
    {
        using var own = new Evaluator();
        return Assert.Throws<EvalException>(() => own.EvalAll(source));
    }

    private const string Positive = "(define (f x) (check-arg x (> x 0) \"positive\") x)\n";

    [Theory]
    [InlineData("((partial f) -1)")]
    [InlineData("((comp identity f) -1)")]
    [InlineData("(define (g) ((partial f) -1))\n(g)")]
    public void A_function_tail_called_by_core_is_still_placed(string call)
    {
        var error = Fails(Positive + call);
        Assert.True(error.Position.IsKnown);
        Assert.Equal(2, error.Position.Line);
        Assert.Contains("^", DiagnosticRenderer.Render(error), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("(await ((partial f) -1))")]
    [InlineData("((partial g) -1)\n(await ((partial g) -1))")]
    [InlineData("(define-async (h) ((partial f) -1))\n(await (h))")]
    public async Task A_function_tail_called_by_core_is_still_placed_in_async_code(string call)
    {
        var source = Positive + "(define-async (g x) (check-arg x (> x 0) \"positive\") x)\n" + call;
        using var own = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(() => own.EvalAllAsync(source));
        Assert.True(error.Position.IsKnown);
        Assert.Contains("^", DiagnosticRenderer.Render(error), StringComparison.Ordinal);
    }

    // Not enumerable, but with the members that put! and has? use.
    public sealed class Slots
    {
        public int this[int index]
        {
            get => index;
            set => throw new ArgumentOutOfRangeException(nameof(index));
        }

        public bool Contains(int item) => throw new ArgumentOutOfRangeException(nameof(item));
    }

    [Theory]
    [InlineData("(put! slots 10 1)")]
    [InlineData("(has? slots 10)")]
    [InlineData("(get slots 10)")]
    public void A_dotnet_exception_can_still_be_caught_by_its_type(string call)
    {
        using var own = new Evaluator();
        Assert.Equal(":caught", own
            .EvalAll($"(define slots (new Lispish.Tests.ReviewDiagnosticTests+Slots))\n" +
                     $"(try {call} (catch System.ArgumentOutOfRangeException e :caught))")
            .ToSyntax());
    }

    [Theory]
    [InlineData("(define (f x) (raise-error \"no\" :blame x))\n(f s)")]
    [InlineData("(define (f x) (raise-error nil :blame x))\n(f s)")]
    [InlineData("(define (f x) (check-arg x false \"nothing\"))\n(f s)")]
    [InlineData("(define (f x) (raise-error \"no\" :blame x :actual x))\n(f (list 1 s))")]
    public void Raising_an_error_does_not_read_a_lazy_sequence(string call)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define reads (new System.Collections.Generic.List<object>))\n" +
                          "(define s (map (lambda (x) (.Add reads x) x) (list 1 2 3)))");
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(call));
        DiagnosticRenderer.Render(error);
        Assert.Equal("0", evaluator.EvalAll("(.Count reads)").ToSyntax());
    }

    [Fact]
    public void A_lazy_sequence_shows_what_has_been_read()
    {
        var error = Fails("(define s (map identity (list 1 2 3)))\n(first s)\n(define (f x) (raise-error \"no\" :blame x))\n(f s)");
        Assert.Equal("(1 ...)", error.Diagnostic.Actual);
    }

    private static string[] Trace(EvalException error) =>
        [..error.Diagnostic.Calls.Select(c => $"{c.Function} {c.At.Line}")];

    [Fact]
    public void Thrown_again_later_it_has_no_stale_calls()
    {
        var error = Fails(
            "(define (f) nope)\n(define (g) (list (f)))\n" +
            "(define saved (try (g) (catch System.Exception e e)))\n" +
            "(define (h) (throw saved))\n(define (i) (list (h)))\n(i)");
        Assert.DoesNotContain(Trace(error), c => c.StartsWith("f ", StringComparison.Ordinal) || c.StartsWith("g ", StringComparison.Ordinal));
    }

    [Fact]
    public void Thrown_again_from_its_catch_it_keeps_its_calls()
    {
        var error = Fails(
            "(define (f) nope)\n" +
            "(define (g) (try (list (f)) (catch System.Exception e (throw e))))\n(list (g))");
        Assert.Equal(["f 2", "g 3"], Trace(error));
    }

    [Fact]
    public async Task Thrown_again_from_its_catch_in_async_code_it_keeps_its_calls()
    {
        using var own = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(() => own.EvalAllAsync(
            "(define (f) nope)\n" +
            "(define-async (g) (try (await (System.Threading.Tasks.Task:Delay 1)) (list (f)) (catch System.Exception e (throw e))))\n" +
            "(await (g))"));
        Assert.Equal(["f 2"], Trace(error));
    }

    [Fact]
    public async Task Awaited_twice_a_task_does_not_gather_calls()
    {
        using var own = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(() => own.EvalAllAsync(
            "(define (f) nope)\n" +
            "(define-async (g) (await (System.Threading.Tasks.Task:Delay 1)) (list (f)))\n" +
            "(define t (g))\n" +
            "(define-async (first-wait) (await t))\n" +
            "(define-async (second-wait) (await t))\n" +
            "(try (await (first-wait)) (catch System.Exception e nil))\n" +
            "(await (second-wait))"));
        Assert.DoesNotContain(error.Diagnostic.Calls, c => c.Function == "first-wait");
        Assert.Single(error.Diagnostic.Calls, c => c.Function == "f");
    }

    [Theory]
    [InlineData(1, 100)]
    [InlineData(60, 90)]
    [InlineData(1, 300)]
    public void Two_marks_on_a_long_line_share_its_window(int first, int second)
    {
        var line = new string(Enumerable.Range(0, 400).Select(i => (char)('a' + i % 26)).ToArray());
        var source = new SourceText(null, line);
        var diagnostic = new Diagnostic("Two")
        {
            Source = source,
            Primary = new Label(new SourcePosition(1, second)) { Length = 3 },
            Secondary = [new Label(new SourcePosition(1, first)) { Length = 3 }]
        };
        var lines = DiagnosticRenderer.Render(diagnostic).Split('\n');
        var shown = lines[3];
        Assert.Equal(line.Substring(second - 1, 3), shown.Substring(lines.Single(l => l.Contains('^')).IndexOf('^'), 3));
        if (second - first < 100)
            Assert.Equal(line.Substring(first - 1, 3),
                shown.Substring(lines.Single(l => l.Contains('-') && l.Contains('│')).IndexOf('-'), 3));
    }

    [Fact]
    public void Fmt_in_the_repl_names_the_file_that_does_not_parse()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "broken.lsp");
        File.WriteAllText(path, "(a");
        var output = new StringWriter();
        Repl.Run(new StringReader($"(fmt \"{path}\")\n"), output);
        Assert.Contains("broken.lsp:1:1", output.ToString(), StringComparison.Ordinal);
    }
}
