using Lispish;

namespace Lispish.Tests;

// The core library has a scope of its own, and what a program defines is in a scope inside it.
public sealed class CoreScopeTests
{
    private readonly Evaluator _evaluator = new();

    private string Run(string source) => _evaluator.EvalAll(source).ToSyntax();

    [Fact]
    public void Redefining_list_does_not_change_what_a_core_macro_does() =>
        Assert.Equal("(\"5\" \"mine\")", Run("""
            (define original list)
            (define (list a b) "mine")
            (original (-> 5 str) (list 1 2))
            """));

    [Fact]
    public void Redefining_a_function_does_not_change_the_core_functions_that_call_it() =>
        Assert.Equal("true", Run("""
            (define (empty? x) "mine")
            (every? number? (vector 1 2 3))
            """));

    [Fact]
    public void A_core_macro_that_builds_code_by_hand_calls_the_core()
    {
        var written = new StringWriter();
        var outer = Console.Out;
        Console.SetOut(written);
        try
        {
            Run("""
                (define (println x) "mine")
                (define (doc-string x) "mine")
                (doc first)
                """);
        }
        finally
        {
            Console.SetOut(outer);
        }

        Assert.Contains("first", written.ToString());
    }

    [Fact]
    public void A_program_sees_its_own_definition_from_its_functions_and_macros() =>
        Assert.Equal("\"mine mine\"", Run("""
            (define (before) (list 1 2))
            (defmacro via () `(list 1 2))
            (define (list a b) "mine")
            (str (before) " " (via))
            """));

    [Fact]
    public void Assigning_a_core_name_changes_it_for_the_program_only() =>
        Assert.Equal("(\"mine\" \"5\")", Run("""
            (define original list)
            (define (use) (list 1 2))
            (set! list (lambda (a b) "mine"))
            (original (use) (-> 5 str))
            """));

    [Fact]
    public void Assigning_a_core_name_inside_a_function_changes_it_for_the_program() =>
        Assert.Equal("7", Run("""
            (define (change) (set! count 7))
            (change)
            count
            """));

    [Fact]
    public void A_method_added_to_a_core_generic_is_used_by_the_core() =>
        Assert.Equal("\"P, P\"", Run("""
            (defrecord p (x))
            (defmethod to-str ((v p)) "P")
            (join ", " (vector (p 1) (p 2)))
            """));

    [Fact]
    public void A_generic_function_of_the_programs_own_leaves_the_core_one_alone() =>
        Assert.Equal("(\"mine\" \"a\")", Run("""
            (define original list)
            (defgeneric to-str (x))
            (defmethod to-str (x) "mine")
            (original (to-str 1) (str "a"))
            """));

    [Fact]
    public void A_host_function_with_a_core_name_is_the_programs_only()
    {
        _evaluator.Define("list", _ => new StringValue("host"));

        Assert.Equal("\"5\"", Run("(-> 5 str)"));
        Assert.Equal("\"host\"", Run("(list)"));
    }

    [Fact]
    public void A_library_module_is_not_changed_by_what_the_program_defines() =>
        Assert.Equal("(1)", Run("""
            (require lispish.common-lisp :refer (mapcar 1+))
            (define (map f coll) "mine")
            (mapcar 1+ '(0))
            """));

    [Fact]
    public void A_module_name_referred_over_a_core_one_is_the_programs_only()
    {
        using var folder = new ScriptFolder();
        folder.Write("shapes.lsp", "(module shapes (export list)) (define (list a b) \"mine\")");
        folder.Write("main.lsp", """
            (require "shapes.lsp" :refer (list))
            (.Append log (str (list 1 2) " " (-> 5 str)))
            """);

        Assert.Equal((0, "mine 5", ""), folder.Run("main.lsp"));
    }

    [Fact]
    public void The_names_of_a_program_are_listed_once() =>
        Assert.Equal("1", Run("""
            (define (second a) "mine")
            (count (filter (lambda (n) (equals (lispish-name-name n) 'second)) (names)))
            """));

    [Fact]
    public void The_arity_of_a_core_function_is_the_cores()
    {
        var arity = _evaluator.CoreArity("second");
        Run("(define (second a b c) 1)");

        Assert.Equal(arity, _evaluator.CoreArity("second"));
    }

    [Fact]
    public void A_top_level_function_of_the_program_can_still_be_shared() =>
        Assert.Equal("true", Run("""
            (define (f) 1)
            (define a (atom f))
            true
            """));

    [Fact]
    public void A_name_already_used_is_the_programs_once_it_defines_it() =>
        Assert.Equal("(\"5\" \"mine\" \"mine\")", Run("""
            (define original list)
            (define (use) (list 1 2))
            (use)
            (define (list a b) "mine")
            (original (-> 5 str) (use) (use))
            """));

    [Fact]
    public void A_name_referred_after_it_was_used_is_the_modules()
    {
        using var folder = new ScriptFolder();
        folder.Write("shapes.lsp", "(module shapes (export count)) (define (count x) \"mine\")");
        folder.Write("main.lsp", """
            (define (use) (count (vector 1 2)))
            (.Append log (str (use) " "))
            (require "shapes.lsp" :refer (count))
            (.Append log (str (use)))
            """);

        Assert.Equal((0, "2 mine", ""), folder.Run("main.lsp"));
    }

    [Fact]
    public void A_flow_step_is_the_languages_stage_whatever_the_program_defines() =>
        Assert.Equal("(:map :filter)", Run("""
            (define (flow/map f) "mine")
            (define (flow/filter f) "mine")
            (pipeline p (list 1 2) (ch/map inc) (flow/filter odd?) (ch/each println))
            (list (get (get (get p :nodes) 'inc) :op) (get (get (get p :nodes) 'odd?) :op))
            """));

    [Fact]
    public void A_stage_of_the_programs_own_can_be_a_step() =>
        Assert.Equal(":twice", Run("""
            (defstage twice :kind :stage :op :twice :args (f) :fn-arg f :opts (:id) :output :one :doc "Calls f twice.")
            (pipeline p (list 1) (flow/twice inc) (ch/each println))
            (get (get (get p :nodes) 'inc) :op)
            """));

    [Fact]
    public void A_value_is_displayed_by_the_language_whatever_the_program_defines()
    {
        Run("(define (%display-parts x) \"mine\")");

        var display = _evaluator.DisplayOf(_evaluator.EvalAll("""(show-html "<b>hi</b>")"""));

        Assert.Equal("<b>hi</b>", display!.PlainText);
    }

    // What awaits the call must not carry on inside the evaluation that completes its task.
    [Fact]
    public async Task What_awaits_a_call_of_the_language_does_not_carry_on_inside_the_evaluation_that_ends_it()
    {
        var wait = _evaluator.EvalAll("(define gate (promise-chan)) (lambda () (go (<! gate)))");
        var inside = _evaluator.CallAndAwait(wait).ContinueWith(_ => Evaluator.Current is not null,
            TaskContinuationOptions.ExecuteSynchronously);

        _evaluator.EvalAll("(>! gate 1)");

        Assert.False(await inside);
    }
}
