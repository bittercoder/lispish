namespace Lispish.Tests;

/// <summary>
/// A wrong argument to a function of the library is reported at that argument, by the function's own name, not by
/// whatever it is made of.
/// </summary>
[TestClass(DisableParallelization = true)]
public class LibraryEdgeTests
{
    // What is under the carets, and the whole rendered error.
    private static (string Underlined, string Shown, EvalException Error) Fail(string source)
    {
        using var own = new Evaluator();
        var error = Assert.ThrowsAny<EvalException>(() => own.EvalAll(source));
        var shown = DiagnosticRenderer.Render(error);
        var lines = shown.Split('\n');
        var caret = Array.FindIndex(lines, l => l.Contains('^'));
        Assert.True(caret > 0, shown);
        var from = lines[caret].IndexOf('^');
        var length = lines[caret].Skip(from).TakeWhile(c => c == '^').Count();
        return (lines[caret - 1].Substring(from, length), shown, error);
    }

    [Theory]
    [InlineData("(last 5)", "5", "last")]
    [InlineData("(reverse 5)", "5", "reverse")]
    [InlineData("(some odd? 5)", "5", "some")]
    [InlineData("(some 5 (list 1))", "5", "some")]
    [InlineData("(every? odd? 5)", "5", "every?")]
    [InlineData("(every? 5 (list 1))", "5", "every?")]
    [InlineData("(reduce + 0 5)", "5", "reduce")]
    [InlineData("(reduce + 5)", "5", "reduce")]
    [InlineData("(reduce 5 0 (list 1))", "5", "reduce")]
    [InlineData("(flatten 5)", "5", "flatten")]
    [InlineData("(join \", \" 5)", "5", "join")]
    [InlineData("(join 5)", "5", "join")]
    [InlineData("(concat 1 (list 2))", "1", "concat")]
    [InlineData("(append (list 2) 7)", "7", "concat")]
    [InlineData("(sort 5)", "5", "sort")]
    [InlineData("(sort > 5)", "5", "sort")]
    [InlineData("(sort 5 (list 1))", "5", "sort")]
    [InlineData("((comp inc 5) 1)", "5", "comp")]
    [InlineData("((comp 5) 1)", "5", "comp")]
    [InlineData("((partial 5) 1)", "5", "partial")]
    [InlineData("(complement 5)", "5", "complement")]
    [InlineData("(range \"a\")", "\"a\"", "range")]
    [InlineData("(range 1 nil)", "nil", "range")]
    [InlineData("(nth \"a\" (list 1))", "\"a\"", "nth")]
    [InlineData("(nth 0 5)", "5", "nth")]
    [InlineData("(second 5)", "5", "second")]
    [InlineData("(max \"a\" 1)", "\"a\"", "max")]
    [InlineData("(max 1 \"a\")", "\"a\"", "max")]
    [InlineData("(min 1 2 nil)", "nil", "min")]
    [InlineData("(abs \"a\")", "\"a\"", "abs")]
    [InlineData("(inc nil)", "nil", "inc")]
    [InlineData("(dec \"a\")", "\"a\"", "dec")]
    [InlineData("(pos? nil)", "nil", "pos?")]
    [InlineData("(neg? nil)", "nil", "neg?")]
    [InlineData("(doseq (x 5) x)", "5", "doseq")]
    [InlineData("(define-async (f) (doseq (x 5) (await (go x))))\n(await (f))", "5", "doseq")]
    [InlineData("(dotimes (i \"a\") i)", "\"a\"", "dotimes")]
    public void Blames_the_argument_in_the_name_that_was_written(string source, string underlined, string name)
    {
        var (at, shown, error) = Fail(source);

        Assert.True(at == underlined, shown);
        Assert.StartsWith(name + ": ", error.Message);
        Assert.DoesNotContain("expansion", shown);
    }

    [Fact]
    public void Nth_with_the_collection_first_says_which_comes_first()
    {
        var (_, shown, _) = Fail("(nth (list 1 2) 0)");

        Assert.Contains("nth takes the index first: (nth 0 items).", shown);
    }

    [Fact]
    public void A_concat_is_checked_before_any_of_it_is_read()
    {
        var (at, _, _) = Fail("(define c (concat (range) 5))");

        Assert.Equal("5", at);
    }
}

[TestClass(DisableParallelization = true)]
public class LibraryProcessEdgeTests : IDisposable
{
    private readonly Evaluator _evaluator = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Exception> _crashes = new();

    public LibraryProcessEdgeTests() => _evaluator.ProcessCrashed = (_, error) => _crashes.Enqueue(error);

    public void Dispose() => _evaluator.Dispose();

    // The error of the program, or else of the process that crashed, and what is under its carets.
    private (string Underlined, string Shown) Fail(string source)
    {
        Exception? raised = null;
        try
        {
            _evaluator.EvalAll(source + "\n(<! (timeout 300))");
        }
        catch (EvalException e)
        {
            raised = e;
        }

        if (!_crashes.TryPeek(out var error)) error = raised;
        Assert.True(error is not null, "no error");
        var shown = DiagnosticRenderer.Render(error!);
        var lines = shown.Split('\n');
        var caret = Array.FindIndex(lines, l => l.Contains('^'));
        Assert.True(caret > 0, shown);
        var from = lines[caret].IndexOf('^');
        var length = lines[caret].Skip(from).TakeWhile(c => c == '^').Count();
        return (lines[caret - 1].Substring(from, length), error!.Message + "\n" + shown);
    }

    [Theory]
    [InlineData("(call 5 :x)", "5", "call: expected a pid or a registered name")]
    [InlineData("(tell 5 :x)", "5", "tell: expected a pid or a registered name")]
    [InlineData("(call :s :x \"5\")", "\"5\"", "call: expected a number of milliseconds")]
    [InlineData("(define p (spawn (async-lambda () (await (call 5 :x)))))", "5", "call: ")]
    [InlineData("(define p (spawn (async-lambda () (receive :a 1 (after \"5\" 2)))))", "\"5\"", "receive: after")]
    [InlineData("(define s (spawn supervisor :one-for-one (list 5)))", "(list 5)", "supervisor: a child is made with")]
    [InlineData("(define s (spawn supervisor :one-for-one 5))", "5", "supervisor: expected a list of child specs")]
    [InlineData("(define s (spawn supervisor :one-for-onee (list)))", ":one-for-onee", "supervisor: the strategy")]
    [InlineData("(define s (spawn supervisor :one-for-one (list) :max-restart 1))", ":max-restart", "unknown option")]
    [InlineData("(define s (spawn supervisor :one-for-one (list) :max-restarts -1))", "-1", "supervisor: :max-restarts")]
    [InlineData("(defserver s (init () 1) (tell :go n (reply 1 n)))", "(reply 1 n)", "no caller to reply to")]
    [InlineData("(defserver s (init () 1) (tell :go n (if true (reply 1 n) (noreply n))))\n(tell (spawn s) :go)", "s", "no caller to reply to")]
    [InlineData("(defserver s (init () 1) (call :get n (reply n n)))\n(define-async (f) (await (call (spawn s) :gett 2000)))\n(await (f))", "s", "no call clause fits :gett")]
    [InlineData("(select :default)", ":default", "select: a clause is")]
    [InlineData("(define ch (chan))\n(select (<! ch) x x)", "(<! ch)", "select: a clause is")]
    [InlineData("(define ch (chan))\n(select (<! ch))", "(<! ch)", "select: a clause is")]
    [InlineData("(define ch (chan))\n(select ((<! ch) 5 1))", "5", "select: ")]
    [InlineData("(define ch (chan))\n(select ((>! ch) x 1))", "(>! ch)", "select: ")]
    [InlineData("(select ((chan) x 1) :priority)", ":priority", "select: ")]
    [InlineData("(select (:default 1) (:default 2))", "(:default 2)", "select: ")]
    [InlineData("(ch/map 5 (to-chan (list 1)))", "5", "ch/map: expected a function")]
    [InlineData("(ch/filter 5 (to-chan (list 1)))", "5", "ch/filter: expected a function")]
    [InlineData("(ch/mapcat 5 (to-chan (list 1)))", "5", "ch/mapcat: expected a function")]
    [InlineData("(ch/each 5 (to-chan (list 1)))", "5", "ch/each: expected a function")]
    [InlineData("(ch/reduce 5 0 (to-chan (list 1)))", "5", "ch/reduce: expected a function")]
    [InlineData("(show-svg 5)", "5", "show-svg: expected a string")]
    [InlineData("(show-html 5)", "5", "show-html: expected a string")]
    [InlineData("(show-mermaid 5)", "5", "show-mermaid: expected a string")]
    [InlineData("(display 5 \"x\")", "5", "display: ")]
    [InlineData("(display \"text/html\" 5)", "5", "display: ")]
    public void Blames_what_was_written(string source, string underlined, string message)
    {
        var (at, shown) = Fail(source);

        Assert.True(at == underlined, shown);
        Assert.Contains(message, shown);
        Assert.DoesNotContain("expects (", shown);
        Assert.DoesNotContain("first function", shown);
    }

    [Fact]
    public void A_message_that_no_clause_fits_lists_what_the_clauses_take()
    {
        var (_, shown) = Fail("(defserver s (init () 1) (call :get n (reply n n)))\n" +
            "(define-async (f) (await (call (spawn s) :gett 100)))\n(await (f))");

        Assert.Contains("Did you mean :get? The call clauses take :get.", shown);
    }

    [Fact]
    public void Exit_at_the_top_level_says_how_to_end_a_program()
    {
        var (_, shown) = Fail("(exit 1)");

        Assert.Contains("(System.Environment:Exit 1)", shown);
    }
}
