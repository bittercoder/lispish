using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class RaiseErrorTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Withdraw =
        "(define (withdraw amount)\n  (check-arg amount (> amount 0) \"a positive number\")\n  amount)\n";

    private static EvalException Fails(string source)
    {
        using var own = new Evaluator();
        return Assert.Throws<EvalException>(() => own.EvalAll(source));
    }

    private static async Task<EvalException> FailsAsync(string source)
    {
        using var own = new Evaluator();
        return await Assert.ThrowsAsync<EvalException>(() => own.EvalAllAsync(source));
    }

    private static string Show(EvalException error) => DiagnosticRenderer.Render(error);

    private static (int Line, int Column) At(EvalException error) =>
        (error.Diagnostic.Primary!.At.Line, error.Diagnostic.Primary.At.Column);

    [Fact]
    public void A_requirement_that_fails_underlines_what_the_caller_wrote()
    {
        var error = Fails(Withdraw + "(withdraw (- 5 10))");
        Assert.Equal("withdraw: expected a positive number, got -5 (line 4, column 11)", error.Message);
        Assert.Equal(
            """
            error: Bad argument
              ┌─ input:4:11
              │
            4 │ (withdraw (- 5 10))
              │           ^^^^^^^^ this is an Integer

            The withdraw function expects this argument to be:

                a positive number

            But this argument has this value:

                -5
            """.ReplaceLineEndings("\n"),
            Show(error));
    }

    [Fact]
    public void A_requirement_that_holds_does_nothing()
    {
        using var own = new Evaluator();
        Assert.Equal("3", own.EvalAll(Withdraw + "(withdraw 3)").ToSyntax());
    }

    [Fact]
    public void Every_part_can_be_given()
    {
        var error = Fails(
            "(define (f a b)\n  (raise-error \"b is too big\" :title \"Too big\" :blame b :expected \"small\"\n" +
            "    :actual (+ b 1) :label \"this one\" :hint \"Use less.\"))\n(f 1 2)");
        var diagnostic = error.Diagnostic;
        Assert.Equal("Too big", diagnostic.Title);
        Assert.Equal((4, 6), At(error));
        Assert.Equal("this one", diagnostic.Primary!.Text);
        Assert.Equal("b is too big", diagnostic.Text);
        Assert.Equal("small", diagnostic.Expected);
        Assert.Equal("3", diagnostic.Actual);
        Assert.Equal("Use less.", diagnostic.Hint);
        Assert.Equal("b is too big", error.Detail);
    }

    [Fact]
    public void Without_an_argument_to_blame_the_raise_itself_is_underlined()
    {
        var error = Fails("(define (f)\n  (raise-error \"Nothing to do\" :hint \"Add some.\"))\n(list (f))");
        Assert.Equal("Nothing to do", error.Diagnostic.Title);
        Assert.Equal((2, 3), At(error));
        Assert.Equal("Add some.", error.Diagnostic.Hint);
        Assert.Equal(["f"], error.Diagnostic.Calls.Select(c => c.Function));
    }

    // (f -1) stands on line 4 in each; what is wanted is the column of what is underlined.
    [Theory]
    [InlineData("(list (withdraw -1))", 17)]
    [InlineData("(define (caller) (withdraw -1))\n(caller)", 28)] // a tail call
    [InlineData("(define (caller x) (if true (withdraw x) 0))\n(caller -1)", 39)]
    [InlineData("(define (caller) (do (+ 1 1) (let (y 1) (withdraw (- y 2)))))\n(caller)", 51)]
    [InlineData("(-> -1 (withdraw))", 5)]
    public void The_calling_expression_is_found(string calls, int column) =>
        Assert.Equal((4, column), At(Fails(Withdraw + calls)));

    [Theory]
    [InlineData("(apply withdraw (list -1))")]
    [InlineData("(apply list (map withdraw (list 1 -1)))")]
    public void A_call_with_no_expression_for_the_argument_is_underlined_whole(string call)
    {
        var error = Fails(Withdraw + call);
        var column = call.StartsWith("(apply list") ? 13 : 1;
        Assert.Equal((4, column), At(error));
        Assert.Equal("-1", error.Diagnostic.Actual);
        Assert.Equal("But it was given this value:", error.Diagnostic.ActualIntro);
        Assert.StartsWith("withdraw: ", error.Detail);
    }

    [Fact]
    public void A_function_called_by_core_is_shown_on_the_call_into_core()
    {
        var error = Fails(Withdraw + "(some withdraw (list -1))");
        Assert.Equal((4, 1), At(error));
        Assert.StartsWith("withdraw: ", error.Detail);
    }

    [Fact]
    public void A_check_inside_an_inner_function_blames_the_caller_of_the_outer_one()
    {
        var error = Fails("(define (f n)\n  (apply list (map (lambda (x) (check-arg n (> n 0) \"positive\")) (list 1))))\n(f -1)");
        Assert.Equal((3, 4), At(error));
    }

    [Fact]
    public void A_rest_parameter_is_underlined_when_it_took_one_argument()
    {
        const string source = "(define (f a & more)\n  (check-arg more (empty? more) \"nothing\"))\n";
        Assert.Equal((3, 6), At(Fails(source + "(f 1 2)")));
        Assert.Equal((3, 1), At(Fails(source + "(f 1 2 3)")));
    }

    [Fact]
    public void A_method_blames_its_caller() =>
        Assert.Equal((3, 4), At(Fails(
            "(defgeneric g (x))\n(defmethod g (x) (check-arg x false \"nothing\"))\n(g 1)")));

    [Fact]
    public void Blaming_what_is_not_a_parameter_says_so() =>
        Assert.StartsWith("raise-error: :blame names a parameter of a function or macro around it, and y is not one",
            Fails("(define (f x) (let (y x) (raise-error \"no\" :blame y)))\n(f 1)").Detail);

    [Fact]
    public void An_unknown_option_says_so() =>
        Assert.StartsWith("raise-error expects", Fails("(raise-error \"no\" :colour 1)").Detail);

    [Fact]
    public void It_is_caught_like_any_error()
    {
        using var own = new Evaluator();
        var result = own.EvalAll(Withdraw + "(try (withdraw -1) (catch System.Exception e (.Detail e)))");
        Assert.Equal("\"withdraw: expected a positive number, got -1\"", result.ToSyntax());
    }

    [Fact]
    public void Thrown_again_it_still_blames_the_caller() =>
        Assert.Equal((2, 10), At(Fails(
            "(define (f x) (try (check-arg x false \"nothing\") (catch System.Exception e (throw e))))\n(list (f (+ 1 2)))")));

    [Fact]
    public void An_exception_can_be_given_to_be_caught_by_its_type()
    {
        const string source =
            "(defexception Short (By))\n(define (f x)\n  (raise-error nil :blame x :exception (new Short \"Not enough\" 3)))\n";
        using var own = new Evaluator();
        Assert.Equal("3",
            own.EvalAll(source + "(try (f 1) (catch Short e (.By e)))").ToSyntax());
        var error = Fails(source + "(f 1)");
        Assert.Equal("Not enough", error.Detail);
        Assert.Equal((4, 4), At(error));
    }

    [Theory]
    [InlineData("(require \"bank.lsp\" :as bank)\n(bank/withdraw (- 1 2))", 16)]
    [InlineData("(require \"bank.lsp\" :as bank)\n(define (go) (bank/withdraw -1))\n(go)", 29)]
    public void A_module_underlines_the_file_that_called_it(string main, int column)
    {
        File.WriteAllText(Path.Combine(_folder, "bank.lsp"), "(module bank (export withdraw))\n" + Withdraw);
        var path = Path.Combine(_folder, "main.lsp");
        File.WriteAllText(path, main);
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => own.EvalAll($"(load \"{path}\")"));
        Assert.EndsWith("main.lsp", error.Diagnostic.Primary!.At.File);
        Assert.Equal((2, column), At(error));
        Assert.Contains("^ ", Show(error));
    }

    [Theory]
    [InlineData("(define-async (run) (await (System.Threading.Tasks.Task:Delay 1)) (withdraw -1))")]
    [InlineData("(define-async (run) (await (System.Threading.Tasks.Task:Delay 1)) (list (withdraw -1)))")]
    public async Task An_async_caller_is_underlined(string caller) =>
        Assert.Equal((4, caller.IndexOf("-1", StringComparison.Ordinal) + 1),
            At(await FailsAsync(Withdraw + caller + "\n(await (run))")));

    [Theory]
    [InlineData("(await (f -1))", 11)]
    [InlineData("(define-async (g) (await (f -2)))\n(await (g))", 29)]
    [InlineData("(define-async (g) (list (await (f -2))))\n(await (g))", 35)]
    [InlineData("(await (apply f (list -1)))", 8)]
    public async Task An_async_function_blames_its_caller(string calls, int column)
    {
        var error = await FailsAsync(
            "(define-async (f x)\n  (await (System.Threading.Tasks.Task:Delay 1))\n  (check-arg x (> x 0) \"positive\"))\n" +
            calls);
        Assert.Equal((4, column), At(error));
    }

    // Core functions

    [Theory]
    [InlineData("(get 5 :a)", "get", 6)]
    [InlineData("(has? 5 1)", "has?", 7)]
    [InlineData("(put! 5 1 2)", "put!", 7)]
    [InlineData("(put! nil 1 2)", "put!", 7)]
    public void A_dictionary_function_given_something_else_says_so(string source, string name, int column)
    {
        var error = Fails(source);
        Assert.StartsWith($"{name}: expected a ", error.Detail);
        Assert.Equal((1, column), At(error));
        Assert.Equal($"The {name} function expects this argument to be:", error.Diagnostic.ExpectedIntro);
    }

    [Fact]
    public void A_dictionary_function_keeps_other_errors() =>
        Assert.DoesNotContain("expected a", Fails("(has? (mutable-set System.Int32 1) \"a\")").Detail);

    [Fact]
    public void A_function_called_by_dotnet_is_shown_on_the_call_into_dotnet()
    {
        var error = Fails(Withdraw + "(.Invoke (cast System.Func<object,object> withdraw) -1)");
        Assert.Equal((4, 1), At(error));
        Assert.Equal("Bad argument", error.Diagnostic.Title);
    }

    [Fact]
    public void The_call_that_is_underlined_is_not_listed_again() =>
        Assert.Equal(["g"], Fails(Withdraw + "(define (g) (list (withdraw -1)))\n(list (g))")
            .Diagnostic.Calls.Select(c => c.Function));

    [Fact]
    public void Caught_inside_the_function_it_already_names_the_caller_s_line()
    {
        using var own = new Evaluator();
        Assert.Equal("\"f: expected nothing, got 1 (line 2, column 4)\"", own.EvalAll(
            "(define (f x) (try (check-arg x false \"nothing\") (catch System.Exception e (.Message e))))\n(f 1)")
            .ToSyntax());
    }

    [Fact]
    public void A_sequence_read_later_still_blames_the_caller() =>
        Assert.Equal((2, 16), At(Fails(
            "(define (f x) (lazy-seq (check-arg x false \"nothing\")))\n(apply list (f (+ 1 2)))")));
}
