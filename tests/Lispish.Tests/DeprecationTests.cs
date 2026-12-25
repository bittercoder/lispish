namespace Lispish.Tests;

/// <summary><c>(deprecate name :since "version" :use replacement)</c>, and what running a program says of it.</summary>
public sealed class DeprecationTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private (int Code, string Log, string Errors, List<string> Warnings) Run(string source)
    {
        _folder.Write("main.lsp", "(define (say x) (.Append log (str x \";\")))\n" + source);
        var warnings = new List<string>();
        using var evaluator = new Evaluator();
        evaluator.DeprecationWarning = warnings.Add;
        evaluator.Eval(Parser.Parse("(define log (new System.Text.StringBuilder))"));
        var errors = new StringWriter();
        var code = Script.Run(Path.Combine(_folder.Path, "main.lsp"), [], errors, evaluator);
        var log = evaluator.Eval(Parser.Parse("(.ToString log)")) is StringValue s ? s.Value : "";
        return (code, log, errors.ToString(), warnings);
    }

    private static string At(string warning) => warning[..warning.IndexOf(" (used at ", StringComparison.Ordinal)];

    [Fact]
    public void A_deprecated_function_still_runs_and_warns_once()
    {
        var run = Run("""
            (define (twice x) (* 2 x))
            (define (double-it x) (twice x))
            (deprecate double-it :since "0.2" :use twice)
            (say (double-it 1))
            (say (double-it 2))
            (say (map double-it (list 3)))
            """);

        Assert.Equal((0, "2;4;(6);", ""), (run.Code, run.Log, run.Errors));
        var warning = Assert.Single(run.Warnings);
        Assert.Equal("'double-it' is deprecated since 0.2: use twice instead", At(warning));
        Assert.EndsWith("main.lsp:5:6)", warning);
    }

    [Fact]
    public void A_deprecation_that_nothing_uses_says_nothing()
    {
        var run = Run("(define (old) 1)\n(deprecate old :since \"0.2\")");
        Assert.Equal((0, ""), (run.Code, run.Errors));
        Assert.Empty(run.Warnings);
    }

    [Fact]
    public void The_replacement_may_be_left_out_or_described()
    {
        var run = Run("""
            (define (a) 1)
            (define (b) 2)
            (deprecate a :since "0.2")
            (deprecate b :since "0.3" :use "the :fast option")
            (say (+ (a) (b)))
            """);

        Assert.Equal(["'a' is deprecated since 0.2", "'b' is deprecated since 0.3: use the :fast option instead"],
            run.Warnings.Select(At));
    }

    [Theory]
    [InlineData("(defmacro old (x) `(+ 1 ,x))", "(old 1)", "2;")]
    [InlineData("(defgeneric old (x))\n(defmethod old (x) 5)", "(old 1)", "5;")]
    [InlineData("(define-async (old x) x)", "(await (old 7))", "7;")]
    public void Macros_generic_and_async_functions_warn_too(string definition, string use, string said)
    {
        var run = Run($"{definition}\n(deprecate old :since \"0.2\")\n(say {use})\n(say {use})");

        Assert.Equal((0, said + said, ""), (run.Code, run.Log, run.Errors));
        Assert.Equal("'old' is deprecated since 0.2", At(Assert.Single(run.Warnings)));
    }

    [Fact]
    public void A_built_in_can_be_deprecated()
    {
        var run = Run("(deprecate first :since \"0.2\" :use car)\n(say (first (list 1 2)))");
        Assert.Equal((0, "1;", ""), (run.Code, run.Log, run.Errors));
        Assert.Single(run.Warnings);
    }

    [Theory]
    [InlineData("(define limit 3)", "limit")]
    [InlineData("(define limit (list 1))", "limit")]
    public void What_cannot_warn_cannot_be_deprecated(string definition, string name)
    {
        var run = Run($"{definition}\n(deprecate {name} :since \"0.2\")");
        Assert.Equal(1, run.Code);
        Assert.Contains($"deprecate: {name} is not a function or a macro", run.Errors);
    }

    [Theory]
    [InlineData("(define (area x) x)\n(define surface area)")]
    [InlineData("(defmacro area (x) x)\n(define surface area)")]
    public void Only_the_deprecated_name_of_a_function_warns(string definitions)
    {
        var run = Run($"{definitions}\n(deprecate area :since \"0.2\" :use surface)\n(say (surface 1))");
        Assert.Equal((0, "1;", ""), (run.Code, run.Log, run.Errors));
        Assert.Empty(run.Warnings);
    }

    [Theory]
    [InlineData("(define (old x) x)", "(old 1)")]
    [InlineData("(define-async (old x) x)", "(await (old 1))")]
    [InlineData("(define old +)", "(old 1 0)")]
    public void Deprecating_keeps_what_kind_of_function_it_is(string definition, string use)
    {
        var run = Run($"{definition}\n(define before (str old))\n(deprecate old :since \"0.2\")\n" +
            $"(say (= before (str old)))\n(define-async (go) (await (identity {use})))\n(say {use})");
        Assert.Equal((0, "true;1;", ""), (run.Code, run.Log, run.Errors));
        Assert.Single(run.Warnings);
    }

    [Fact]
    public void Deprecating_a_generic_function_warns_only_by_the_deprecated_name()
    {
        var run = Run("""
            (defgeneric area (x))
            (define surface area)
            (deprecate area :since "0.2" :use surface)
            (defmethod area ((x string)) 1)
            (defmethod surface ((x int)) 2)
            (say (+ (surface "a") (surface 1)))
            """);
        Assert.Equal((0, "3;", ""), (run.Code, run.Log, run.Errors));
        Assert.Empty(run.Warnings);

        run = Run("""
            (defgeneric area (x))
            (define surface area)
            (deprecate area :since "0.2" :use surface)
            (defmethod surface ((x int)) 2)
            (say (area 1))
            (say (= area surface))
            """);
        Assert.Equal((0, "2;true;", ""), (run.Code, run.Log, run.Errors));
        Assert.Single(run.Warnings);
    }

    [Fact]
    public void With_errors_as_json_the_warning_is_json_too()
    {
        _folder.Write("json.lsp", "(define (old) 1)\n(deprecate old :since \"0.2\")\n(old)");
        var errors = new StringWriter();
        Assert.Equal(0, Script.Run(Path.Combine(_folder.Path, "json.lsp"), [], errors, json: true));
        Assert.StartsWith("{", errors.ToString());
        Assert.Contains("is deprecated since 0.2", errors.ToString());
    }

    [Fact]
    public void What_a_module_exports_warns_those_that_require_it()
    {
        _folder.Write("shapes.lsp",
            "(module shapes (export area))\n(define (area x) (* x x))\n(deprecate area :since \"1.4\" :use surface)");
        var run = Run("(require shapes :as s)\n(say (s/area 3))");

        Assert.Equal((0, "9;", ""), (run.Code, run.Log, run.Errors));
        Assert.Equal("'area' is deprecated since 1.4: use surface instead", At(Assert.Single(run.Warnings)));
    }

    [Fact]
    public void A_wrong_call_of_a_deprecated_function_is_still_reported()
    {
        var run = Run("(define (old x) x)\n(deprecate old :since \"0.2\")\n(old 1 2)");
        Assert.Equal(1, run.Code);
        Assert.Contains("old takes 1 argument", run.Errors);
    }

    [Theory]
    [InlineData("(deprecate old)", "deprecate needs :since")]
    [InlineData("(deprecate old :since 0.2)", ":since")]
    [InlineData("(deprecate old :since \"0.2\" :instead car)", "deprecate has no :instead option")]
    [InlineData("(deprecate old :since \"0.2\" :use)", "has no value")]
    [InlineData("(deprecate \"old\" :since \"0.2\")", "name of a definition")]
    [InlineData("(deprecate nothing :since \"0.2\")", "nothing")]
    public void What_is_written_wrong_is_an_error(string form, string message)
    {
        var run = Run("(define (old) 1)\n" + form);
        Assert.Equal(1, run.Code);
        Assert.Contains(message, run.Errors);
    }
}
