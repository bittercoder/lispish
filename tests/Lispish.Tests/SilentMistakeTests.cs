namespace Lispish.Tests;

// Mistakes that used to be taken without a word. Runs alone, as kept source is shared.
[TestClass(DisableParallelization = true)]
public sealed class SilentMistakeTests
{
    private static string Rendered(string source)
    {
        using var own = new Evaluator();
        return DiagnosticRenderer.Render(Assert.ThrowsAny<EvalException>(() => own.EvalAll(source)));
    }

    private static string Lines(string text) => text.ReplaceLineEndings("\n");

    [Fact]
    public void A_defserver_clause_of_an_unknown_kind_is_underlined_with_the_one_meant() => Assert.Equal(
        Lines("""
            error: Unknown clause
              ┌─ input:3:4
              │
            3 │   (cal :get n (reply n n)))
              │    ^^^ defserver has no cal clause

            Did you mean call? The clauses are init, call, tell, info and terminate.

                (defserver counter
                  (init (s) s)
                  (call :get n (reply n n)))
            """),
        Rendered("(defserver counter\n  (init (s) s)\n  (cal :get n (reply n n)))"));

    [Fact]
    public void A_second_init_clause_is_an_error_that_shows_the_first() => Assert.Equal(
        Lines("""
            error: Clause written twice
              ┌─ input:3:3
              │
            2 │   (init () 1)
              │   ----------- the first one
            3 │   (init () 2))
              │   ^^^^^^^^^^^ a second init clause

            Keep one init clause.
            """),
        Rendered("(defserver s\n  (init () 1)\n  (init () 2))"));

    [Theory]
    [InlineData("(init () 1) 5", "defserver: a clause is a list that starts with init, call, tell, info or terminate, not 5")]
    [InlineData("(init () 1) ()", "defserver: a clause is a list that starts with init, call, tell, info or terminate, not ()")]
    [InlineData("(init () 1) (\"call\" :a s 1)", "defserver: a clause is a list that starts with init, call, tell, info or terminate, not (\"call\" :a s 1)")]
    [InlineData("(init) (call :a s (reply 1 s))", "defserver: an init clause is (init (parameter...) body...)")]
    [InlineData("(init () 1) (call :a s)", "defserver: a call clause is (call pattern state body...)")]
    [InlineData("(init () 1) (tell :a)", "defserver: a tell clause is (tell pattern state body...)")]
    [InlineData("(init () 1) (info)", "defserver: an info clause is (info pattern state body...)")]
    [InlineData("(init () 1) (terminate r)", "defserver: a terminate clause is (terminate reason state body...)")]
    [InlineData("(init () 1) (terminate r s 1) (terminate r s 2)", "defserver: there is more than one terminate clause")]
    [InlineData("(init () 1) (call :a 5 (reply 1 2))", "defserver: a call clause takes a name for the state, not 5")]
    public void A_defserver_clause_of_the_wrong_shape_is_an_error(string clauses, string message)
    {
        var said = Rendered($"(defserver s {clauses})");
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => own.EvalAll($"(defserver s {clauses})"));
        Assert.Equal(message, error.Detail);
        Assert.Contains("┌─ input:1:", said);
        Assert.DoesNotContain("%", said);
    }

    // Runs a program that starts a process, and gives what its crash says.
    private static string Crash(string source)
    {
        var crashed = new TaskCompletionSource<string>();
        using var own = new Evaluator { ProcessCrashed = (_, e) => crashed.TrySetResult(DiagnosticRenderer.Render(e)) };
        own.EvalAll(source);
        Assert.True(crashed.Task.Wait(TimeSpan.FromSeconds(10)), "the process did not crash");
        return crashed.Task.Result;
    }

    [Theory]
    [InlineData(":max-restart 1", "supervisor: unknown option :max-restart", "Did you mean :max-restarts? The options are :max-restarts and :per.", 49)]
    [InlineData(":bogus 1", "supervisor: unknown option :bogus", "The options are :max-restarts and :per.", 49)]
    [InlineData(":max-restarts", "supervisor: :max-restarts has no value", null, 49)]
    [InlineData(":max-restarts \"3\"", "supervisor: :max-restarts is a whole number, 0 or more, not \"3\"", null, 63)]
    [InlineData(":per -1", "supervisor: :per is a number of milliseconds, more than 0, not -1", null, 54)]
    public void A_supervisor_option_that_is_wrong_crashes_it_at_that_option(string options, string title, string? hint, int column)
    {
        var said = Crash($"(define s (spawn supervisor :one-for-one (list) {options}))");
        Assert.Contains(title, said);
        if (hint is not null) Assert.Contains(hint, said);
        Assert.Contains($"┌─ input:1:{column}", said);
        Assert.Contains("(spawn supervisor", said);
    }

    [Fact]
    public void A_supervisor_child_that_is_not_a_child_spec_says_how_to_make_one()
    {
        var said = Crash("(spawn supervisor :one-for-one (list 5))");
        Assert.Contains("supervisor: a child is made with (child id function argument...), not 5", said);
        Assert.Contains("┌─ input:1:32", said);
        Assert.DoesNotContain("drop", said);
    }

    [Theory]
    [InlineData("(child 1 2)", "a child's function")]
    [InlineData("(permanent nil)", "a child spec, from child")]
    [InlineData("(transient (list 1))", "a child spec, from child")]
    [InlineData("(temporary 5)", "a child spec, from child")]
    public void A_child_spec_is_checked_as_it_is_made(string source, string expected)
    {
        var said = Rendered(source);
        Assert.Contains(expected, said);
        Assert.Contains("┌─ input:1:", said);
    }

    [Theory]
    [InlineData("(receive :go 1 :after 50)", "1:16", "^^^^^^")]
    [InlineData("(receive :go 1 :after -1)", "1:16", "^^^^^^")]
    [InlineData("(receive :go 1 :after \"x\")", "1:16", "^^^^^^")]
    [InlineData("(receive (after 10 :a) :go 1)", "1:10", "^^^^^^^^^^^^^")]
    [InlineData("(receive (after 10 :a) (after 20 :b))", "1:10", "^^^^^^^^^^^^^")]
    [InlineData("(receive :go 1 :after 50 :late)", "1:16", "^^^^^^")]
    [InlineData("(receive :go :when true 1 (after 10 :a) :b)", "1:27", "^^^^^^^^^^^^^")]
    public void A_receive_timeout_that_is_not_the_last_after_clause_is_an_error(string receive, string at, string caret)
    {
        // It is checked where it is written, so it need not be called.
        var said = Rendered($"(define-async (f) {receive})\n(await (f))");
        var column = int.Parse(at.Split(':')[1]) + "(define-async (f) ".Length;
        Assert.StartsWith("error: Misplaced timeout", said);
        Assert.Contains("Write (after milliseconds body...) as the last clause.", said);
        Assert.Contains($"input:1:{column}", said);
        Assert.Contains(caret, said);
    }

    // :after is a message like any other where it is a pattern with a result.
    [Theory]
    [InlineData("(receive :after 1 :other 2)", "1")]
    [InlineData("(receive :after :when true 1 :other 2)", "1")]
    [InlineData("(receive :other (after 1 :x) :after 2 :more 3)", "2")]
    public void A_receive_may_wait_for_the_message_after(string receive, string expected)
    {
        using var own = new Evaluator();
        Assert.Equal(expected, own.EvalAll(
            $"(define out (chan 1))\n(define p (spawn (async-lambda () (>! out {receive}))))\n(send p :after)\n(<! out)")
            .ToSyntax());
    }

    // None of these waits for the task, which is where the error used to stay.
    [Theory]
    [InlineData("(onto-chan! 5 (list 1))", "1:13", "a channel")]
    [InlineData("(onto-chan! (chan) 5)", "1:20", "a collection")]
    [InlineData("(to-chan 5)", "1:10", "a collection")]
    [InlineData("(to-chan \"ab\")", "1:10", "a collection")]
    [InlineData("(flow/control 5 \"pause\")", "1:1", "expected a running flow")]
    public void A_function_that_starts_work_checks_what_it_is_given_first(string source, string at, string expected)
    {
        var said = Rendered(source);
        Assert.Contains(expected, said);
        Assert.Contains($"input:{at}", said);
    }

    [Theory]
    [InlineData(":pause")]
    [InlineData("\"nope\"")]
    public void Flow_control_refuses_an_action_it_does_not_have(string action) => Assert.Contains(
        "flow/control: the action is \"pause\", \"resume\" or \"stop\"",
        Rendered($"(define f (flow/start (flow f (a (flow/source (list 1))) (b (flow/sink (lambda (x) x)) :in a))))\n(flow/control f {action})"));

    [Theory]
    [InlineData("(reduce + 1 (list 1) 5)", "reduce: too many arguments")]
    [InlineData("(range 1 2 3 4)", "range: too many arguments")]
    [InlineData("(join \",\" (list 1) 5)", "join: too many arguments")]
    [InlineData("(sort > (list 1 2) 9)", "sort: too many arguments")]
    [InlineData("(pad-left 5 \"a\" #\\. #\\x)", "Wrong number of arguments")]
    [InlineData("(pad-right 5 \"a\" #\\. #\\x)", "Wrong number of arguments")]
    [InlineData("(center 5 \"a\" #\\. 1)", "Wrong number of arguments")]
    [InlineData("(get {:a 1} :b 2 3)", "Wrong number of arguments")]
    [InlineData("(stop-server :normal 1 2 3)", "stop-server: too many arguments")]
    public void An_argument_too_many_is_an_error_at_the_call(string source, string message)
    {
        var said = Rendered(source);
        Assert.Contains(message, said);
        Assert.Contains("input:1:1", said);
    }

    [Fact]
    public void An_option_that_onto_chan_does_not_have_is_underlined()
    {
        var said = Rendered("(onto-chan! (chan 1) (list 1) :keep)");
        Assert.Contains("onto-chan! has no :keep option", said);
        Assert.Contains("input:1:31", said);
    }

    [Theory]
    [InlineData("(flow/start (flow f))")]
    [InlineData("(flow/run (flow f \"does nothing\"))")]
    public void A_flow_with_no_nodes_cannot_be_started(string source) =>
        Assert.Contains("flow f: has no nodes, so there is nothing to run", Rendered(source));

    private const string Counter = """
        (defserver counter
          (init (n) n)
          (call :get n (reply n n))
          (call :boom n (reply (first n) n)))
        (define c (spawn counter 7))

        """;

    [Fact]
    public void A_server_can_be_called_from_outside_a_process()
    {
        using var own = new Evaluator();
        Assert.Equal("7", own.EvalAll(Counter + "(await (call c :get))").ToSyntax());
    }

    [Fact]
    public void A_call_from_outside_a_process_hears_that_the_server_ended()
    {
        using var own = new Evaluator { ProcessCrashed = (_, _) => { } };
        var error = Assert.Throws<EvalException>(() => own.EvalAll(Counter + "(await (call c :boom))"));
        Assert.Contains("call: the server ended before it answered", error.Message);
    }

    private const string Cl = "(require lispish.common-lisp :refer (let let* defclass make-instance defmethod))\n";

    [Theory]
    [InlineData("(let ((x 1 2)) x)", "let: a binding is (name value), not (x 1 2)")]
    [InlineData("(let* ((x 1) (y 2 3)) x)", "let: a binding is (name value), not (y 2 3)")]
    [InlineData("(let ((x 1) (y 2 3)) x)", "let: a binding is (name value), not (y 2 3)")]
    [InlineData("(defclass s () ((a :initarg :a)))\n(make-instance 's :b 1)", "make-instance: s has no initarg :b")]
    [InlineData("(defclass s () ((a :initarg :a)))\n(make-instance 's :a)", "make-instance: :a has no value")]
    public void Common_Lisp_refuses_what_it_used_to_drop(string source, string said)
    {
        var shown = Rendered(Cl + source);
        Assert.Contains("error:", shown);
        Assert.Contains("input:", shown);
        Assert.Equal(said, Assert.Throws<EvalException>(() => new Evaluator().EvalAll(Cl + source)).Detail);
    }

    [Fact]
    public void Defstage_refuses_an_option_it_does_not_have()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() =>
            evaluator.EvalAll("(defstage thing :kind :stage :op :thing :dorp 1)"));
        Assert.Contains("defstage: unknown option :dorp", error.Detail);
    }
}
