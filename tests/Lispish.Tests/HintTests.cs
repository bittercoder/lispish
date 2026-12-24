using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class HintTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static EvalException Fails(string source, Evaluator? evaluator = null)
    {
        using var own = new Evaluator();
        return Assert.Throws<EvalException>(() => (evaluator ?? own).EvalAll(source));
    }

    private static Diagnostic Explains(string source) => Fails(source).Diagnostic;

    // What the source says once the one fix is made in it, or no fix at all where none is expected.
    private static void Rewrites(string? corrected, string source, Diagnostic diagnostic)
    {
        if (corrected is null) Assert.Empty(diagnostic.Fixes);
        else Assert.Contains(corrected, Fix.Apply(source, Assert.Single(diagnostic.Fixes).Edits));
    }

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

                (+ total 1)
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
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => own.Eval(new Symbol("nope")));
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
        using var evaluator = new Evaluator();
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

    [Fact]
    public void Calling_what_is_not_a_function_says_what_it_is()
    {
        var error = Fails("(define x 5)\n(x 1)");
        Assert.Equal("Not a function: x (line 2, column 2)", error.Message);
        Assert.Equal(
            """
            error: Not a function
              ┌─ input:2:2
              │
            2 │ (x 1)
              │  ^ this is an Integer

            Only a function can be called, and the first item of a list is what is called.

            But this has the value:

                5
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("(1 2 3)", "To write a list of values, use (list 1 2 3) or '(1 2 3).")]
    [InlineData("(\"a\" \"b\")", "To write a list of values, use (list \"a\" \"b\") or '(\"a\" \"b\").")]
    [InlineData("(:id 1)", "A keyword is not a function. To look an entry up, use (get collection :id).")]
    [InlineData("(define x 5) (x)", null)]
    [InlineData("(define f (async-lambda () (await (System.Threading.Tasks.Task:FromResult 1)) (1 2))) (await (f))",
        "To write a list of values, use (list 1 2) or '(1 2).")]
    public void Calling_what_is_not_a_function_may_have_a_hint(string source, string? hint)
    {
        var diagnostic = Explains(source);
        Assert.Equal(("Not a function", hint), (diagnostic.Title, diagnostic.Hint));
    }

    [Theory]
    [InlineData("(5)", "Parentheses always mean a call, so (5) calls 5. To give the value itself, write it without them: 5. "
        + "To make a list of it, use (list 5) or '(5).")]
    [InlineData("(if false (5) (4))", "Parentheses always mean a call, so (4) calls 4. To give the value itself, write it "
        + "without them: 4. To make a list of it, use (list 4) or '(4).\n\nDid you mean:")]
    public void A_value_alone_in_parentheses_says_to_leave_them_off(string source, string hint) =>
        Assert.Equal(hint, Explains(source).Hint);

    [Theory]
    [InlineData("(if (= 1 2) then (5) else (4))", "(if (= 1 2) 5 4)")]
    [InlineData("(if true then 5)", "(if true 5)")]
    [InlineData("(if false then 5)", "(if false 5)")]
    [InlineData("(if true 5 else 4)", "(if true 5 4)")]
    [InlineData("(if test true then 1 else 2)", "(if true 1 2)")]
    [InlineData("(define (f) (if true then (g) else 2)) (f)", "(if true (g) 2)")]
    [InlineData("(await ((async-lambda () (if true then 1 else 2))))", "(if true 1 2)")]
    public void Naming_the_parts_of_if_shows_it_written_without_them(string source, string corrected)
    {
        var diagnostic = Explains(source);
        Assert.Equal("The parts of if are given by position", diagnostic.Title);
        Assert.Contains("given by position", diagnostic.Text);
        Rewrites(corrected, source, diagnostic);
    }

    [Fact]
    public void The_parts_of_if_may_be_the_names_of_variables()
    {
        using var own = new Evaluator();
        Assert.Equal("2", own.EvalAll("(define then 1) (define else 2) (if false then else)").ToSyntax());
    }

    [Theory]
    [InlineData("(define (add a b) (+ a b)) (add a 1 b 2)", "(add 1 2)")]
    [InlineData("(defrecord Order (id total)) (Order id 1 total (+ 1 1))", "(Order 1 (+ 1 1))")]
    [InlineData("(defgeneric area (shape)) (area shape 1)", "(area 1)")]
    [InlineData("(define (add a b) (+ a b)) (add a b)", null)]
    [InlineData("(map f coll)", null)]
    [InlineData("(define (f a &key b) a) (f 1 b 2)", "(f 1 :b 2)")]
    public void Naming_a_parameter_in_a_call_says_arguments_go_by_position(string source, string? corrected)
    {
        var diagnostic = Explains(source);
        Assert.Equal("Unbound symbol", diagnostic.Title);
        Assert.Contains("name of a parameter", diagnostic.Text);
        Rewrites(corrected, source, diagnostic);
    }

    [Theory]
    [InlineData("(define (add a b) (+ a b)) (add totl 1)")]
    [InlineData("(define (add a b) (+ a b)) (+ a 1)")]
    public void A_name_that_is_no_parameter_of_the_function_called_is_only_unbound(string source) =>
        Assert.Null(Explains(source).Text);

    [Theory]
    [InlineData("(cond test false result 1 test true result 2)", "(cond false 1 true 2)")]
    [InlineData("(cond false (1) else (2))", "(cond false 1 true 2)")]
    [InlineData("(cond true then 5)", "(cond true 5)")]
    public void Naming_the_parts_of_cond_shows_it_written_without_them(string source, string corrected)
    {
        var diagnostic = Explains(source);
        Assert.Contains("cond takes a test and then its result", diagnostic.Text);
        Rewrites(corrected, source, diagnostic);
    }

    [Fact]
    public void Naming_a_parameter_of_a_macro_shows_the_call_without_the_names()
    {
        var diagnostic = Explains("(defmacro m (a b) `(list ,a ,b)) (m a 1 b 2)");
        Assert.Equal("Wrong number of arguments", diagnostic.Title);
        Assert.EndsWith("Did you mean:", diagnostic.Hint);
        Rewrites("(m 1 2)", "(defmacro m (a b) `(list ,a ,b)) (m a 1 b 2)", diagnostic);
    }

    [Fact]
    public void A_macro_given_a_parameter_name_in_place_of_a_value_says_so() =>
        Assert.Contains("name of a parameter of m", Explains("(defmacro m (a) a) (m a)").Text);

    [Theory]
    [InlineData("(System.Math:Max val1 1 val2 2)", "(System.Math:Max 1 2)")]
    [InlineData("(new System.Version major 1 minor 2)", "(new System.Version 1 2)")]
    [InlineData("(.Substring \"hello\" startIndex 1 length 2)", "(.Substring \"hello\" 1 2)")]
    [InlineData("(define s \"hello\") (.Substring s startIndex 1)", "(.Substring s 1)")]
    [InlineData("(.Append (new System.Text.StringBuilder) value 1)", "(.Append (new System.Text.StringBuilder) 1)")]
    [InlineData("(System.Math:Abs value)", null)]
    public void Naming_a_parameter_of_a_dotnet_member_says_arguments_go_by_position(string source, string? corrected)
    {
        var diagnostic = Explains(source);
        Assert.Contains("name of a parameter", diagnostic.Text);
        Rewrites(corrected, source, diagnostic);
    }

    [Theory]
    [InlineData("(define name x expr 5)", "(define x 5)")]
    [InlineData("(define x expr 5)", "(define x 5)")]
    [InlineData("(let (name x value 1) x)", "(let (x 1) x)")]
    [InlineData("(let (x 1) body x)", "(let (x 1) x)")]
    [InlineData("(lambda parameters (x) body x)", "(lambda (x) x)")]
    [InlineData("((lambda (x) body x) 1)", "(lambda (x) x)")]
    [InlineData("(defmacro name m (a) a)", "(defmacro m (a) a)")]
    [InlineData("(cast Type System.Int32 value 1)", "(cast System.Int32 1)")]
    [InlineData("(as type System.Int32 1)", "(as System.Int32 1)")]
    [InlineData("(typeof Type System.Int32)", "(typeof System.Int32)")]
    [InlineData("(define x 1) (set! place x value 5)", "(set! x 5)")]
    [InlineData("(throw exception (new System.Exception))", "(throw (new System.Exception))")]
    [InlineData("(do expr 1 expr 2)", "(do 1 2)")]
    [InlineData("(and expr true expr false)", "(and true false)")]
    [InlineData("(or expr false)", "(or false)")]
    [InlineData("(new Type System.Text.StringBuilder)", "(new System.Text.StringBuilder)")]
    [InlineData("(using (name x value (new System.IO.MemoryStream)) x)", "(using (x (new System.IO.MemoryStream)) x)")]
    [InlineData("(defrecord name Order fields (id))", "(defrecord Order (id))")]
    public void Naming_the_parts_of_a_special_form_shows_it_written_without_them(string source, string corrected)
    {
        var diagnostic = Explains(source);
        Assert.Contains("not words to write", diagnostic.Text);
        Rewrites(corrected, source, diagnostic);
    }

    [Theory]
    [InlineData("(let (value 1) other)")]
    [InlineData("(define name 1 2)")]
    [InlineData("(define value 1) (do value missing)")]
    public void A_variable_called_as_a_part_is_left_alone(string source) => Assert.Empty(Explains(source).Fixes);

    [Theory]
    [InlineData("(define (add parameter a parameter b) a)", "(define (add a b) a)")]
    [InlineData("(lambda (parameter a parameter b) a)", "(a b)")]
    [InlineData("(defmacro m (parameter a parameter b) a)", "(a b)")]
    [InlineData("(defgeneric area (parameter a parameter b))", "(defgeneric area (a b))")]
    [InlineData("(defgeneric name area parameters (shape))", "(defgeneric area (shape))")]
    [InlineData("(defgeneric area (s)) (defmethod name area parameters (s) body 1)", "(defmethod area (s) 1)")]
    [InlineData("(defprotocol name P (function go parameters (self)))", "(defprotocol P (go (self)))")]
    [InlineData("(defprotocol P (go (self))) (extend type string protocol P (function go parameters (self) body 1))", "(extend string P (go (self) 1))")]
    [InlineData("(defexception Name Oops fields (id))", "(defexception Oops (id))")]
    [InlineData("(try 1 (catch type System.Exception name e 2))", "(try 1 (catch System.Exception e 2))")]
    [InlineData("(try body 1 (finally body 2))", "(try 1 (finally 2))")]
    [InlineData("(defclass name Point (property name X type System.Int32))", "(defclass Point (property X System.Int32))")]
    [InlineData("(defclass C (method name Go parameters (this) type System.Int32 body 1))", "(defclass C (method Go (this) System.Int32 1))")]
    [InlineData("(definterface name I (Go (this) ReturnType System.Int32))", "(definterface I (Go (this) System.Int32))")]
    [InlineData("(reify (:implements interface System.IDisposable (Dispose parameters (this) body 1)))", "(reify (:implements System.IDisposable (Dispose (this) 1)))")]
    public void Naming_the_parts_of_a_form_with_clauses_shows_it_written_without_them(string source, string corrected)
    {
        var diagnostic = Explains(source);
        Assert.Contains("not words to write", diagnostic.Text);
        Rewrites(corrected, source, diagnostic);
    }

    [Theory]
    [InlineData("(defclass C (property name System.String get) (property Y Nope))")]
    [InlineData("(defclass C (constructor (this (name System.String))) (property Y Nope))")]
    [InlineData("(defgeneric area (parameter) 5)")]
    public void Members_and_parameters_called_as_parts_are_left_alone(string source) =>
        Assert.Empty(Explains(source).Fixes);

    [Theory]
    [InlineData("(try (prnt \"x\") (catch System.IO.IOException name (str name)))")]
    [InlineData("(try 1 (catch Nope name (str name)))")]
    [InlineData("(defclass C (property type System.String get) (property Y Nope))")]
    [InlineData("(defclass C (method name (this) Nope 1))")]
    [InlineData("(defgeneric area (parameter x) 5)")]
    [InlineData("(let (conn (opn) name 1 value 2) conn)")]
    [InlineData("(defclass C (event Name System.EventHandler) (method Go (this) System.Void (raise-event this Name this System.EventArgs:Empty))) (define c (new C)) (add! (.Name c) (lambda (s e) (boom))) (.Go c)")]
    public void An_error_that_is_not_about_part_names_is_not_shown_as_one(string source) =>
        Assert.DoesNotContain("not words to write", Explains(source).Text ?? "");

    [Theory]
    [InlineData("(define a 1) (define b 2) (define (add a b) (+ a b)) (add a 10 b 20)", "(add 10 20)")]
    [InlineData("(define id 1) (define total 2) (defrecord Order (id total)) (Order id 7 total 8)", "(Order 7 8)")]
    [InlineData("(define (greet name) name) (define name \"Bob\") (greet name \"!\")", null)]
    [InlineData("(define a 1) (define b 2) (define (f) (define (add a b) a) (add a 5 b 2)) (f)", "(add 5 2)")]
    [InlineData("(define a 1) (define (add a b) a) (add a a a a)", null)]
    [InlineData("(define (add a b) a) (add 1 2 3 4)", null)]
    public void Names_that_are_also_variables_are_found_by_there_being_too_many_arguments(string source, string? corrected)
    {
        var diagnostic = Explains(source);
        Assert.Equal("Wrong number of arguments", diagnostic.Title);
        if (corrected is null) Assert.Null(diagnostic.Hint);
        else Assert.EndsWith("Did you mean:", diagnostic.Hint);
        Rewrites(corrected, source, diagnostic);
    }

    [Fact]
    public void A_default_that_cannot_be_read_back_does_not_stop_the_error_being_shown() =>
        Assert.Equal("Wrong number of arguments",
            Explains("(defmacro make (n o) `(lambda (,n &optional (,o ,+)) ,n)) (define g (make x f)) (g 1 2 3 4)").Title);

    [Fact]
    public void A_class_may_be_redefined_with_its_parts_named()
    {
        const string source = "(defclass C) (defclass name C (property X System.Int32))";
        Rewrites("(defclass C (property X System.Int32))", source, Explains(source));
    }

    [Theory]
    [InlineData("(define (make) \"hello\") (.Substring (make) startIndex 1)", "(.Substring (make) 1)")]
    [InlineData("(define (make) (new System.Text.StringBuilder)) (.Append (make) value 1)", "(.Append (make) 1)")]
    [InlineData("(.Substring (.ToUpper \"hello\") startIndex 1 length 2)", "(.Substring (.ToUpper \"hello\") 1 2)")]
    [InlineData("(define (make) \"hello\") (define (f) (.Substring (make) startIndex 1)) (f)", "(.Substring (make) 1)")]
    [InlineData("(define (make) \"hello\") (await ((async-lambda () (.Substring (make) startIndex 1))))", "(.Substring (make) 1)")]
    [InlineData("(define (make) \"hello\") (await ((async-lambda () (.Substring (await (System.Threading.Tasks.Task:FromResult (make))) startIndex 1))))", "(.Substring (await (System.Threading.Tasks.Task:FromResult (make))) 1)")]
    [InlineData("(define (make) (new System.Collections.Generic.List<System.String>)) (.Add (cast System.Collections.Generic.IList<System.String> (make)) item \"a\")", "(.Add (cast System.Collections.Generic.IList<System.String> (make)) \"a\")")]
    [InlineData("(define (make) 5) (.ToString (make) provider nil)", "(.ToString (make) nil)")]
    [InlineData("(define (make) true) (.CompareTo (make) value false)", "(.CompareTo (make) false)")]
    [InlineData("(define (make) #\\a) (.CompareTo (make) value #\\b)", "(.CompareTo (make) #\\b)")]
    public void The_type_a_method_was_to_be_called_on_is_found_from_the_object(string source, string corrected)
    {
        var diagnostic = Explains(source);
        Assert.Contains("name of a parameter", diagnostic.Text);
        Rewrites(corrected, source, diagnostic);
    }

    [Theory]
    [InlineData("(define (make) (new System.Collections.Generic.List<System.Int32>)) (.ConvertAll<System.String> (make) converter str)", "(.ConvertAll<System.String> (make) str)")]
    [InlineData("(System.Linq.Enumerable:Repeat<System.Int32> element 1 3)", "(System.Linq.Enumerable:Repeat<System.Int32> 1 3)")]
    public void A_method_written_with_type_arguments_is_found_by_its_name(string source, string corrected) =>
        Rewrites(corrected, source, Explains(source));

    [Theory]
    [InlineData("(define (make) \"hello\") (-> (make) (.Substring startIndex 1 length 2))")]
    [InlineData("(doto (new System.Text.StringBuilder) (.Insert index 0 value \"x\"))")]
    public void A_step_that_leaves_its_target_to_a_macro_is_not_shown_corrected(string source) =>
        Assert.Empty(Explains(source).Fixes);

    [Fact]
    public void A_name_in_a_macro_of_a_module_is_looked_up_in_that_module()
    {
        var path = _folder.Write("strings.lsp", "(module strings (export shout))\n(define helper \"x\")\n"
            + "(defmacro shout () `(.Concat \"a\" helpr))");
        var diagnostic = Explains($"(require {new StringValue(path).ToSyntax()} :refer (shout)) (shout)");
        Assert.Contains("helper", diagnostic.Hint);
    }

    [Fact]
    public void A_method_on_nil_says_only_that_the_name_is_unbound()
    {
        var diagnostic = Explains("(define (make) nil) (.Substring (make) startIndex 1)");
        Assert.Equal("Unbound symbol", diagnostic.Title);
        Assert.Empty(diagnostic.Fixes);
    }

    [Fact]
    public void The_target_of_a_method_is_not_evaluated_again_to_explain_an_error()
    {
        using var evaluator = new Evaluator();
        var error = Fails("(define made (new System.Text.StringBuilder)) "
            + "(define (make) (.Append made \"x\") made) (.Append (make) value 1)", evaluator);
        Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal("\"x\"", evaluator.EvalAll("(.ToString made)").ToSyntax());
    }

    [Fact]
    public void A_generic_function_with_no_method_lists_those_it_has()
    {
        var error = Fails("(defgeneric area (s))\n(defmethod area ((s string)) 1)\n(defmethod area ((s list)) 2)\n(area 1)");
        var diagnostic = error.Diagnostic;
        Assert.Equal("No method", diagnostic.Title);
        Assert.Equal("area has no method for (Integer)", diagnostic.Primary!.Text);
        Assert.Equal(("It has methods for:", "(string)\n(list)"), (diagnostic.ExpectedIntro, diagnostic.Expected));
    }

    [Theory]
    [InlineData("(defgeneric area (s)) (area 1)", "It has no methods yet. Add one with defmethod.")]
    [InlineData("(defprotocol P (go (self))) (go 1)", "Use extend to give the type the protocol P.")]
    public void A_function_with_no_method_says_how_to_add_one(string source, string hint) =>
        Assert.Equal(hint, Explains(source).Hint);

    [Theory]
    [InlineData("(.Lenght \"abc\")", "System.String has no public instance member named Lenght.", "Did you mean Length?")]
    [InlineData("System.Int32:MaxVal", "System.Int32 has no public static member named MaxVal.", "Did you mean MaxValue?")]
    [InlineData("(System.Math:Sqr 4)", "System.Math has no public static member named Sqr.", "Did you mean Sqrt?")]
    [InlineData("(set! (.Capactiy (new System.Text.StringBuilder)) 1)",
        "System.Text.StringBuilder has no public instance member named Capactiy.", "Did you mean Capacity?")]
    public void An_unknown_member_suggests_one_there_is(string source, string text, string hint)
    {
        var diagnostic = Explains(source);
        Assert.Equal(("Unknown member", text, hint), (diagnostic.Title, diagnostic.Text, diagnostic.Hint));
    }

    [Fact]
    public void A_member_like_no_other_lists_those_there_are()
    {
        var hint = Explains("(.Zzzzzzzz (new System.Object))").Hint;
        Assert.Equal("Its members are Equals, GetHashCode, GetType and ToString.", hint);
    }

    [Theory]
    [InlineData("(System.Math:Sqrt \"a\")", "(String)", "(Double)")]
    [InlineData("(.IndexOf \"abc\" 1 2 3 4)", "(Integer Integer Integer Integer)", "(Character)")]
    [InlineData("(new System.Version true)", "(Boolean)", "(String)")]
    public void Arguments_that_no_method_takes_are_shown_with_what_would_do(string source, string given, string one)
    {
        var diagnostic = Explains(source);
        Assert.Equal("No method takes these arguments", diagnostic.Title);
        Assert.Equal(given, diagnostic.Actual);
        Assert.Contains(one, diagnostic.Expected!.Split('\n'));
    }

    [Fact]
    public void A_character_too_high_for_a_char_is_named_as_a_rune()
    {
        var diagnostic = Explains("(System.Char:IsDigit #\\😀)");
        Assert.Equal("(Rune)", diagnostic.Actual);
        Assert.Contains("above FFFF", diagnostic.Hint);
    }

    [Theory]
    [InlineData("(/ 1 0)", 6)]
    [InlineData("(/ 10 2 (- 1 1))", 9)]
    [InlineData("(/ 0)", 4)]
    [InlineData("(/ 1.5M 0M)", 9)]
    public void Division_by_zero_underlines_the_divisor(string source, int column)
    {
        var error = Fails(source);
        Assert.Equal("Division by zero (line 1, column 1)", error.Message);
        var diagnostic = error.Diagnostic;
        Assert.Equal(("Division by zero", column, "this is zero"),
            (diagnostic.Title, diagnostic.Primary!.At.Column, diagnostic.Primary.Text));
    }

    [Fact]
    public void Division_by_zero_with_no_divisor_written_underlines_the_call() =>
        Assert.Equal(1, Explains("(apply / (list 1 0))").Primary!.At.Column);

    [Theory]
    [InlineData("(mutable-dict (\"a\" 1) (nil 2))", "Nil key", 24, "this key is nil")]
    [InlineData("(mutable-dict (\"a\" 1) (\"a\" 2))", "Duplicate key", 24, "this key is already in the dict")]
    public void A_bad_key_of_a_dict_is_underlined(string source, string title, int column, string label)
    {
        var diagnostic = Explains(source);
        Assert.Equal((title, column, label),
            (diagnostic.Title, diagnostic.Primary!.At.Column, diagnostic.Primary.Text));
    }
}
