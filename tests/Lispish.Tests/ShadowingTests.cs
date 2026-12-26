namespace Lispish.Tests;

/// <summary>
/// But for the reserved names, a built-in form is an ordinary binding: what a program binds to its name is what the name
/// means where that binding is seen, and lisp/name is still the form.
/// </summary>
public class ShadowingTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(define (cond x) x) (cond 1)", "1")]
    [InlineData("(define (and a b) (list a b)) (and false 2)", "(false 2)")]
    [InlineData("(defmacro or (x) x) (or 3)", "3")]
    [InlineData("(defrecord new (a)) (new-a (new 1))", "1")]
    [InlineData("(let (let (lambda (x) x)) (let 2))", "2")]
    [InlineData("(define (f cast) (cast 2)) (f (lambda (x) x))", "2")]
    [InlineData("((lambda (and) (and 1)) (lambda (x) x))", "1")]
    [InlineData("(define (f) (define (typeof x) x) (typeof 4)) (f)", "4")]
    [InlineData("(try (throw (new System.Exception \"x\")) (catch System.Exception mutable-set (.Message mutable-set)))", "\"x\"")]
    public void ABindingHidesABuiltInForm(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(define (f let) 1) (f 2) (let (x 2) x)", "2")]
    [InlineData("(define (f) (define (and x) x) (and 1)) (f) (and true false)", "false")]
    public void AndOnlyWhereTheBindingIsSeen(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(define (and a b) 0) (lisp/and true 2)", "2")]
    [InlineData("(define (cond x) x) (lisp/cond false 1 :else 2)", "2")]
    [InlineData("(define (let x) x) (lisp/let (a 1) a)", "1")]
    [InlineData("(define (map f xs) 0) (lisp/map inc (list 1))", "(2)")]
    [InlineData("(define (when x) x) (lisp/when true 5)", "5")]
    [InlineData("(define first 1) (lisp/first (list 7))", "7")]
    [InlineData("(define (f first) (lisp/first first)) (f (list 8))", "8")]
    [InlineData("(lisp/if true 1 2)", "1")]
    [InlineData("(define (f) (lisp/define x 3) x) (f)", "3")]
    public void LispSlashNameReachesTheOriginal(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("quote")] [InlineData("quasiquote")] [InlineData("unquote")] [InlineData("unquote-splicing")]
    [InlineData("module")] [InlineData("needs")] [InlineData("if")] [InlineData("do")] [InlineData("define")]
    [InlineData("set!")] [InlineData("lambda")] [InlineData("defmacro")] [InlineData("try")] [InlineData("throw")]
    [InlineData("await")] [InlineData("require")] [InlineData("import")]
    public void AReservedNameCannotBeBound(string name)
    {
        foreach (var source in new[]
        {
            $"(define {name} 1)", $"(define ({name}) 1)", $"(defmacro {name} () 1)", $"(let ({name} 1) 1)",
            $"((lambda ({name}) 1) 2)", $"(define (f &optional {name}) 1)", $"(set! {name} 1)",
            $"(defrecord {name} (a))", $"(define lisp/{name} 1)"
        })
        {
            var error = Assert.Throws<EvalException>(() => Eval(source));
            Assert.Contains("is a reserved name", error.Detail);
        }
    }

    [Fact]
    public void TheReservedNamesAreForms() =>
        Assert.All(Evaluator.ReservedNames, name => Assert.NotNull(Evaluator.CoreForms.Find(name)));

    [Fact]
    public void NothingIsBoundToAFormsNameToStartWith()
    {
        using var evaluator = new Evaluator();
        Assert.All(Evaluator.CoreForms.Names, name => Assert.False(evaluator.IsDefined(name), name));
    }

    [Fact]
    public void ATemplateKeepsWhatItMeantWhereItWasWritten() => Assert.Equal("(false 1)", Eval("""
        (defmacro both (a b) `(and ,a ,b))
        (define (f and) (list (both true false) (and 1)))
        (f (lambda (x) x))
        """));

    [Fact]
    public void ATemplateMeansTheProgramsOwnWhereItIsWrittenInItsSight() => Assert.Equal("mine", Eval("""
        (define (and a b) 'mine)
        (defmacro both (a b) `(and ,a ,b))
        (both true false)
        """));

    [Theory]
    [InlineData("(define (lazy-seq x) x) (define-async (f) (lazy-seq (await (System.Threading.Tasks.Task:FromResult 1)))) (.Result (f))", "1")]
    [InlineData("(define (using a b) b) (define-async (f) (using 1 (await (System.Threading.Tasks.Task:FromResult 2)))) (.Result (f))", "2")]
    [InlineData("(define (new x) x) (define (f) (new 3)) (define-async (g) (await (System.Threading.Tasks.Task:FromResult (f)))) (.Result (g))", "3")]
    [InlineData("(define-async (f) (lisp/await (System.Threading.Tasks.Task:FromResult 4))) (.Result (f))", "4")]
    public void AnAsyncFunctionReadsTheNameTheSameWay(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(require lispish.common-lisp :refer (let cond)) (let ((x 1)) (cond ((= x 1) 'one) (t 'two)))", "one")]
    [InlineData("(require lispish.common-lisp :refer (let)) (lisp/let (x 1) x)", "1")]
    [InlineData("(require lispish.common-lisp :refer (dotimes cond)) (define n 0) (dotimes (i 3) (set! n (+ n i))) n", "3")]
    public void CommonLispsFormsAreOrdinaryBindings(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void ARequireCannotRenameToAReservedName()
    {
        var error = Assert.Throws<EvalException>(() =>
            Eval("(require lispish.common-lisp :refer (cond) :rename ((cond if)))"));
        Assert.Contains("is a reserved name", error.Detail);
    }

    // A column expression reads the head of a list as running code does.
    [Theory]
    [InlineData("(define (new x) (* x 10))", "(new :a)", "#(10 20)")]
    [InlineData("(define (cast a b) (+ a b))", "(cast :a :a)", "#(2 4)")]
    [InlineData("(define (let a) (- a 1))", "(let :a)", "#(0 1)")]
    [InlineData("(define (and a b) b)", "(lisp/and (> :a 1) true)", "#(false true)")]
    public void AColumnExpressionCallsTheProgramsOwn(string define, string expression, string expected) =>
        Assert.Equal(expected, Eval($"""
            (require lispish.frames :as f)
            {define}
            (f/column (f/with (f/columns :a (list 1 2)) :b {expression}) :b)
            """));

    [Theory]
    [InlineData("(lisp/let (abc 1) ab|)", true)]
    [InlineData("(let (abc 1) ab|)", true)]
    [InlineData("(define (let x y) y)\n(let (abc 1) ab|)", false)]
    public void CompletionKnowsWhetherTheFormBinds(string source, bool bound)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        var found = new Completer(evaluator).Complete(source.Remove(cursor, 1), cursor);
        Assert.Equal(bound, found.Items.Contains("abc"));
    }
}
