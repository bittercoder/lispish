namespace Lispish.Tests;

// What the tools that need no language server do with a macro that declares its shape.
[TestClass(DisableParallelization = true)]
public sealed class MacroShapeToolTests : IDisposable
{
    private const string Macros =
        """
        (defmacro for-range ((name from to) & body)
          (declare (shape ((:name name) from (:outside to)) & body))
          `(map (lambda (,name) ,@body) (range ,from ,to)))
        (defmacro deftwice (name value)
          (declare (shape (:define name :function) value))
          `(define (,name) (* 2 ,value)))
        (defmacro guarded (& forms)
          (declare (shape & body (:clause finally & forms)))
          nil)

        """;

    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static Completions Complete(string marked, Evaluator? evaluator = null)
    {
        using var own = new Evaluator();
        var cursor = marked.IndexOf('|');
        return new Completer(evaluator ?? own).Complete(marked.Remove(cursor, 1), cursor);
    }

    [Theory]
    [InlineData("(for-range (index 0 3) (print ind|")]
    [InlineData("(deftwice index 1)\n(print ind|")]
    public void Completion_offers_the_names_that_a_shaped_macro_binds(string marked) =>
        Assert.Contains("index", Complete(Macros + marked).Items);

    [Theory]
    [InlineData("(for-range (index 0 ind|")]
    [InlineData("(for-range (index 0 3) 1)\n(print ind|")]
    public void Completion_offers_no_name_that_is_not_seen(string marked) =>
        Assert.DoesNotContain("index", Complete(Macros + marked).Items);

    [Fact]
    public void Completion_offers_the_word_of_a_clause() =>
        Assert.Contains("finally", Complete(Macros + "(guarded 1 (fin|").Items);

    [Fact]
    public void Completion_goes_by_a_macro_that_the_session_has()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Macros);
        Assert.Contains("index", Complete("(for-range (index 0 3) (print ind|", evaluator).Items);
    }

    [Fact]
    public void Signature_help_shows_the_shape()
    {
        using var evaluator = new Evaluator();
        var text = Macros + "(for-range (i 0 3) (print i) ";
        var line = new SignatureHelper(evaluator).At(text, text.Length)!;
        Assert.Equal("(for-range (name from to) [body...])", line.Label);
        Assert.Equal(1, line.Active);
    }

    [Fact]
    public void Doc_shows_the_shape()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Macros);
        Assert.Equal("\"(for-range (name from to) [body...])\"",
            evaluator.EvalAll("(doc-string 'for-range)").ToSyntax());
    }

    [Fact]
    public void The_formatter_indents_the_body_under_the_macro()
    {
        const string macro =
            "(defmacro with-db (name & forms)\n  (declare (shape (:name name) & body))\n  nil)\n";
        const string formatted = macro + "(with-db db\n  (query db)\n  (close db))\n";
        var crooked = string.Join('\n', formatted.Split('\n').Select(line => line.TrimStart()));
        Assert.Equal(formatted, Formatter.Format(crooked));
    }

    private (int Code, string Problems) Check(string main)
    {
        _folder.Write("loops.lsp", "(module loops (export for-range deftwice guarded))\n" + Macros);
        _folder.Write("main.lsp", main);
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Check.Run(Path.Combine(_folder.Path, "main.lsp"), output, errors);
        return (code, _folder.Said(errors));
    }

    [Theory]
    [InlineData("(require \"loops.lsp\" :as l)\n(define (f) (l/for-range (i 0) i))\n")]
    [InlineData("(require \"loops.lsp\" :refer (for-range))\n(define (f) (for-range (i 0) i))\n")]
    public void Check_reports_a_call_that_does_not_fit_without_running_it(string program)
    {
        var (code, problems) = Check(program);
        Assert.Equal(1, code);
        Assert.Contains("to is missing from (name from to)", problems);
        Assert.Contains("[body...])", problems);
    }

    [Theory]
    [InlineData("(require \"loops.lsp\" :as l)\n(define (f) (l/for-range (i 0 3) (+ i 1)))\n")]
    [InlineData("(require \"loops.lsp\" :refer (deftwice))\n(deftwice twelve 6)\n(define (f) (twelve))\n")]
    public void Check_says_nothing_of_what_fits(string program) => Assert.Equal((0, ""), Check(program));

    [Fact]
    public void Check_looks_inside_the_parts_that_are_code()
    {
        var (_, problems) = Check("(require \"loops.lsp\" :refer (for-range))\n(define (f) (for-range (i 0 3) (+ i oops)))\n");
        Assert.Contains("'oops' is not defined", problems);
        Assert.DoesNotContain("'i' is not defined", problems);
    }

    [Fact]
    public void Check_reports_a_declaration_that_is_wrong()
    {
        var (_, problems) = Check("(defmacro m (x) (declare (shape x y)) x)\n");
        Assert.Contains("this allows 2 arguments, but m takes 1 argument", problems);
    }
}
