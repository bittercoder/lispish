namespace Lispish.Tests;

// Mistakes that used to end the process, or print the insides of Lispish. Runs alone, as kept source is shared.
[TestClass(DisableParallelization = true)]
public sealed class CrashTests
{
    private static string Rendered(string source)
    {
        using var own = new Evaluator();
        return DiagnosticRenderer.Render(Assert.ThrowsAny<EvalException>(() => own.EvalAll(source)));
    }

    private static string Result(string source)
    {
        using var own = new Evaluator();
        return own.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("5", "5", "an Integer")]
    [InlineData("\"x\"", "\"x\"", "a String")]
    [InlineData("nil", "nil", "nil")]
    public void Swap_given_something_to_set_says_it_takes_a_function(string written, string shown, string kind)
    {
        var caret = new string('^', written.Length);
        Assert.Equal(
            $"""
            error: Type mismatch
              ┌─ input:2:10
              │
            2 │ (swap! a {written})
              │          {caret} this is {kind}

            The swap! function expects this argument to be of this type:

                Function

            But this argument has this value:

                {shown}

            swap! calls the function with the atom's value. To set the atom to {shown}, use reset!.
            """.ReplaceLineEndings("\n"),
            Rendered($"(define a (atom 1))\n(swap! a {written})"));
    }

    [Theory]
    [InlineData("(str (lambda (x) x))", "\"#<function>\"")]
    [InlineData("(str (atom 1))", "\"#<atom 1>\"")]
    public void A_value_is_written_as_Lispish_wherever_it_is_made_text(string source, string expected) =>
        Assert.Equal(expected, Result(source));

    [Theory]
    [InlineData("(define a (atom nil))\n(reset! a a)\n(str a)", "\"#<atom #<atom ...>>\"")]
    [InlineData("(define a (atom nil))\n(define b (atom a))\n(reset! a b)\n(str a)", "\"#<atom #<atom #<atom ...>>>\"")]
    public void An_atom_that_holds_itself_can_be_written(string source, string expected) =>
        Assert.Equal(expected, Result(source));

    // A host function stands for a fault in Lispish itself, which no program should be able to reach.
    private static Evaluator Faulty()
    {
        var own = new Evaluator();
        own.Define("boom", _ => throw new InvalidCastException("Unable to cast object of type 'Lispish.IntValue'."));
        own.Define("refuse", _ => throw new ArgumentException("the number is taken"));
        return own;
    }

    [Fact]
    public void A_fault_inside_a_built_in_is_a_Lispish_error_at_the_call()
    {
        using var own = Faulty();
        var error = Assert.Throws<EvalException>(() => own.EvalAll("(define x 1)\n(+ x (boom x))"));
        Assert.IsType<InvalidCastException>(error.InnerException);
        Assert.Equal(
            """
            error: Internal error
              ┌─ input:2:6
              │
            2 │ (+ x (boom x))
              │      ^^^^^^^^ boom could not use what it was given

            This is a fault in Lispish (InvalidCastException), not only in your code. Check the arguments of this call, and report it with the code that caused it.
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void What_a_host_function_throws_keeps_its_words_and_its_type()
    {
        using var own = Faulty();
        var error = Assert.Throws<EvalException>(() => own.EvalAll("(refuse)"));
        Assert.Equal("refuse: the number is taken (line 1, column 1)", error.Message);
        Assert.Equal("\"the number is taken\"",
            own.EvalAll("(try (refuse) (catch System.ArgumentException e (.Message e)))").ToSyntax());
    }

    [Theory]
    [InlineData("(boom)")]
    [InlineData("(apply boom (list))")]
    [InlineData("(first (map boom (list 1)))")]
    public void Any_way_of_calling_it_gives_a_Lispish_error(string source)
    {
        using var own = Faulty();
        Assert.Throws<EvalException>(() => own.EvalAll(source));
    }

    [Fact]
    public void The_repl_goes_on_after_a_fault()
    {
        using var own = Faulty();
        var output = new StringWriter();
        Repl.Run(new StringReader("(boom)\n(+ 1 1)\n"), output, own);
        Assert.Contains("error: Internal error", output.ToString());
        Assert.Contains("lispish> 2", output.ToString());
        Assert.DoesNotContain("   at ", output.ToString());
    }

    [Fact]
    public void A_script_reports_a_fault_and_gives_the_exit_code()
    {
        using var folder = new ScriptFolder();
        using var own = Faulty();
        var errors = new StringWriter();
        Assert.Equal(1, Script.Run(folder.Write("a.lsp", "(boom)"), [], errors, own));
        Assert.Contains("boom could not use what it was given", errors.ToString());
        Assert.DoesNotContain("   at ", errors.ToString());
    }

    // On a thread of .NET's own there is nothing to catch an error, which would end the process.
    [Theory]
    [InlineData("(define t (new System.Threading.Thread (lambda () (first 5))))\n(.Start t)\n(.Join t)")]
    [InlineData("(define done (new System.Threading.ManualResetEventSlim))\n"
        + "(System.Threading.ThreadPool:QueueUserWorkItem (lambda (s) (try (first 5) (finally (.Set done)))))\n(.Wait done)\n"
        + "(.Wait (System.Threading.Tasks.Task:Delay 200))")]
    public void An_error_in_a_callback_that_dotnet_calls_is_reported_and_the_script_goes_on(string source)
    {
        using var folder = new ScriptFolder();
        using var own = new Evaluator();
        var written = new StringWriter();
        var file = folder.Write("a.lsp", source + "\n(define after true)");
        Assert.Equal(0, Script.Run(file, [], TextWriter.Synchronized(written), own));
        Assert.Equal("true", own.EvalAll("after").ToSyntax());
        var said = written.ToString();
        Assert.StartsWith("Unhandled error in a function that .NET called:", said);
        Assert.Contains("a.lsp:", said);
        Assert.Contains("The first function expects", said);
        Assert.DoesNotContain("   at ", said);
    }

    [Fact]
    public void An_error_in_a_callback_that_Lispish_is_waiting_for_still_reaches_it()
    {
        using var own = new Evaluator();
        own.UnhandledCallbackError = _ => Assert.Fail("the error has somewhere to go");
        Assert.Throws<EvalException>(() => own.EvalAll(
            "(define xs (new System.Collections.Generic.List<System.Int32>))\n(.Add xs 1)\n(.ForEach xs (lambda (x) (first x)))"));
    }

    // Parallel runs a body on threads of its own too, but it waits for them and throws what they threw.
    [Fact]
    public void An_error_in_a_parallel_body_reaches_the_call_that_waits_for_it()
    {
        using var own = new Evaluator();
        var reported = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        own.UnhandledCallbackError = reported.Add;
        var error = Assert.Throws<EvalException>(() => own.EvalAll(
            "(System.Threading.Tasks.Parallel:For 0 64 (lambda (i) (System.Threading.Thread:Sleep 5) (first i)))"));
        Assert.Contains("first: expected a list", error.Detail);
        Assert.Empty(reported);
    }

    [Fact]
    public void A_superclass_list_in_defclass_is_an_unknown_member_with_what_to_write_instead() => Assert.Equal(
        """
        error: Unknown member
          ┌─ input:1:17
          │
        1 │ (defclass point () (field x System.Int32))
          │                 ^^ defclass has no () member

        A class has no list of superclasses. Leave it out, or write (:extends Type) to extend one.
        """.ReplaceLineEndings("\n"),
        Rendered("(defclass point () (field x System.Int32))"));

    [Theory]
    [InlineData("(", "", ")")]
    [InlineData("(+ 1 ", "1", ")")]
    [InlineData("(if (if ", "true", " 1 2) 1 2)")]
    public void Deeply_nested_source_is_an_error_and_not_a_stack_overflow(string open, string middle, string close)
    {
        var source = string.Concat(Enumerable.Repeat(open, 200_000)) + middle
                                                                     + string.Concat(Enumerable.Repeat(close, 200_000));
        using var evaluator = new Evaluator();
        // The parser or the evaluator says so, whichever runs out of stack first.
        var error = Assert.ThrowsAny<Exception>(() => evaluator.EvalAll(source));
        Assert.True(error is EvalException or ParseException, error.GetType().Name);
        Assert.Contains("The code is nested too deeply", error.Message);
        Assert.Contains("The code is nested too deeply", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void Nested_code_on_a_thread_with_little_stack_is_an_error()
    {
        // Built, not parsed: the parser stops at 1000 levels, which an optimized build can evaluate in this stack.
        var add = (List)Parser.Parse("(+ 1 1)");
        var code = add[1];
        for (var i = 0; i < 100_000; i++) code = new List(add[0], add[1], code);
        Exception? thrown = null;
        var thread = new Thread(() =>
        {
            using var evaluator = new Evaluator();
            thrown = Record.Exception(() => evaluator.Eval(code));
        }, maxStackSize: 512 * 1024);
        thread.Start();
        thread.Join();
        Assert.Equal("The code is nested too deeply", Assert.IsType<EvalException>(thrown).Detail);
    }

    // A task keeps what its delegate threw for whoever waits for it, so it must be thrown and not reported.
    [Theory]
    [InlineData("(await (System.Threading.Tasks.Task:Run (as System.Action (lambda () (first 5)))))")]
    [InlineData("(define t (new System.Threading.Tasks.Task (as System.Action (lambda () (first 5)))))\n(.Start t)\n(await t)")]
    [InlineData("(await (.StartNew System.Threading.Tasks.Task:Factory (as System.Action (lambda () (first 5)))))")]
    public void An_error_in_an_action_that_a_task_runs_reaches_what_awaits_it(string source)
    {
        using var own = new Evaluator();
        own.UnhandledCallbackError = _ => Assert.Fail("the error has somewhere to go");
        var error = Assert.Throws<EvalException>(() => own.EvalAll(source));
        Assert.Contains("first: expected a list", error.Detail);
    }

    [Fact]
    public void An_error_in_an_action_reaches_a_method_that_catches_on_its_own_thread()
    {
        using var own = new Evaluator();
        own.UnhandledCallbackError = _ => Assert.Fail("the error has somewhere to go");
        Assert.Contains("first: expected a list", own.EvalAll(
            "(Lispish.Tests.OwnThread:Run (lambda () (first 5)))").ToSyntax());
    }

    // An event that a task raises, too.
    [Fact]
    public void An_error_in_a_handler_of_an_event_raised_in_a_task_reaches_what_awaits_it()
    {
        using var own = new Evaluator();
        own.UnhandledCallbackError = _ => Assert.Fail("the error has somewhere to go");
        Assert.Throws<EvalException>(() => own.EvalAll(
            "(define r (new Lispish.Tests.OwnThread))\n(add! (.Rang r) (lambda () (first 5)))\n(await (.RingInATask r))"));
    }

    // What nothing outside .NET itself would catch, and what an event raises on a thread, is still reported.
    [Theory]
    [InlineData("(define done (new System.Threading.ManualResetEventSlim))\n"
        + "(define t (new System.Threading.Timer (lambda (s) (try (first 5) (finally (.Set done))))))\n"
        + "(.Change t 1 -1)\n(.Wait done)\n(.Wait (System.Threading.Tasks.Task:Delay 200))")]
    [InlineData("(define r (new Lispish.Tests.OwnThread))\n(add! (.Rang r) (lambda () (first 5)))\n(.RingOnAThread r)")]
    [InlineData("(define done (new System.Threading.ManualResetEventSlim))\n"
        + "(define t (new System.Timers.Timer 1.0))\n(set! (.AutoReset t) false)\n"
        + "(add! (.Elapsed t) (lambda (s e) (try (first 5) (finally (.Set done)))))\n"
        + "(.Start t)\n(.Wait done)\n(.Wait (System.Threading.Tasks.Task:Delay 200))")]
    [InlineData("(define done (new System.Threading.ManualResetEventSlim))\n"
        + "(System.Threading.ThreadPool:RegisterWaitForSingleObject (.WaitHandle done) "
        + "(lambda (s timed-out) (first 5)) nil 1 true)\n(.Wait (System.Threading.Tasks.Task:Delay 300))")]
    [InlineData("(define source (new System.Threading.CancellationTokenSource))\n"
        + "(.Register (.Token source) (as System.Action (lambda () (first 5))))\n(.CancelAfter source 1)\n"
        + "(.Wait (System.Threading.Tasks.Task:Delay 300))")]
    public void An_error_that_nothing_would_see_is_still_reported(string source)
    {
        using var own = new Evaluator();
        var reported = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        own.UnhandledCallbackError = reported.Enqueue;
        own.EvalAll(source);
        Assert.Contains("first: expected a list", Assert.IsType<EvalException>(Assert.Single(reported)).Detail);
    }
}

public sealed class OwnThread
{
    public event Action? Rang;

    public static string Run(Action action)
    {
        var caught = "nothing was thrown";
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                caught = e.Message;
            }
        });
        thread.Start();
        thread.Join();
        return caught;
    }

    public Task RingInATask() => Task.Run(() => Rang?.Invoke());

    public void RingOnAThread()
    {
        var thread = new Thread(() => Rang?.Invoke());
        thread.Start();
        thread.Join();
    }
}
