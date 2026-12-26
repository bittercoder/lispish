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

    // Each way that a name is bound has to say so, or a list that starts with it would still be taken for the form. Each
    // evaluator hears only of its own, so another's having heard does not hide a way that was missed.
    [Theory]
    [InlineData("((lambda (new) (new 1)) (lambda (x) 'mine))")]
    [InlineData("(define (f new) (new 1)) (f (lambda (x) 'mine))")]
    [InlineData("(define (f &optional new) (new 1)) (f (lambda (x) 'mine))")]
    [InlineData("(define (f &key new) (new 1)) (f :new (lambda (x) 'mine))")]
    [InlineData("(define (f & new) ((lambda () (new 1)))) (define (g new) (new 1)) (g (lambda (x) 'mine))")]
    [InlineData("(defmacro m (new) `(,new 1)) (m (lambda (x) 'mine))")]
    [InlineData("(define-async (f new) (new 1)) (.Result (f (lambda (x) 'mine)))")]
    [InlineData("((=> new (new 1)) (lambda (x) 'mine))")]
    [InlineData("(defgeneric g (let)) (defmethod g (let) (let 1)) (g (lambda (x) 'mine))")]
    [InlineData("(defprotocol P (p (me let))) (defrecord r (a)) (extend r P (p (me let) (let 1))) (p (r 1) (lambda (x) 'mine))")]
    [InlineData("(defclass C (method M (this (new System.Object)) System.Object (new 1))) (.M (new C) (lambda (x) 'mine))")]
    [InlineData("(let (new (lambda (x) 'mine)) (new 1))")]
    [InlineData("(match (list (lambda (x) 'mine)) (list new) (new 1))")]
    [InlineData("(define (new x) 'mine) (new 1)")]
    public void EveryWayOfBindingIsHeardOf(string source) => Assert.Equal("mine", Eval(source));

    // What was found in code is found again once a form's name has been bound, as it may no longer be the form.
    [Fact]
    public void WhatAnAsyncFunctionWaitsForIsReadAgain()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define-async (f) (identity (lazy-seq (await (System.Threading.Tasks.Task:FromResult 7)))))");
        Assert.Throws<EvalException>(() => evaluator.EvalAll("(first (.Result (f)))"));
        evaluator.EvalAll("(define (lazy-seq x) x)");
        Assert.Equal("7", evaluator.EvalAll("(.Result (f))").ToSyntax());
    }

    [Theory]
    [InlineData("(define (col x) (* x 10))", "(col :a)", "#(10 20)")]
    [InlineData("(define (lit x) (* x 10))", "(lit :a)", "#(10 20)")]
    [InlineData("(define (desc x) (* x 10))", "(desc :a)", "#(10 20)")]
    [InlineData("", "(+ (lisp/lit 1) (lisp/col \"a\"))", "#(2 3)")]
    public void AColumnWordIsTheProgramsOwnWhereItDefinesOne(string define, string expression, string expected) =>
        Assert.Equal(expected, Eval($"""
            (require lispish.frames :as f)
            {define}
            (f/column (f/with (f/columns :a (list 1 2)) :b {expression}) :b)
            """));

    [Fact]
    public void ADocIsOfWhatTheNameMeans()
    {
        using var evaluator = new Evaluator();
        var form = evaluator.DocOf("and");
        var map = evaluator.DocOf("map");
        evaluator.EvalAll("(define (and a b) \"Mine.\" b) (define (map f) \"My map.\" f) (define when 1)");
        Assert.Equal("Mine.", evaluator.DocOf("and"));
        Assert.Equal(("function", "(and a b)"), evaluator.Describe("and"));
        Assert.Equal("(and a b)", evaluator.Brief("and"));
        Assert.Equal("value", evaluator.Brief("when"));
        Assert.Equal(form, evaluator.DocOf("lisp/and"));
        Assert.Equal("special-form", evaluator.Describe("lisp/and")?.Kind);
        Assert.Equal(map, evaluator.DocOf("lisp/map"));
        Assert.Equal("special-form", evaluator.Describe("or")?.Kind);
    }

    [Theory]
    [InlineData("(define (col n) (* n 2))", "(col :a)", false)]
    [InlineData("", "(lisp/col \"a\")", true)]
    public void AGroupKeyReadsColAsAColumnExpressionDoes(string define, string key, bool column)
    {
        var source = $"""
            (require lispish.frames :as f)
            {define}
            (f/agg (f/group-by (f/rows #(:a) #(#(1) #(1) #(2))) {key}) :n (count))
            """;
        if (column) Assert.Contains("2 rows", Eval(source));
        else Assert.Contains("needs a name", Assert.Throws<EvalException>(() => Eval(source)).Message);
    }

    // A name that the code being read binds for itself hides the form there, before any of it has run.
    [Theory]
    [InlineData("(define-async (f) (let (lazy-seq (lambda (x) x)) (lazy-seq (await (System.Threading.Tasks.Task:FromResult 1))))) (.Result (f))")]
    [InlineData("(define-async (f) (do (define (lazy-seq x) x) (lazy-seq (await (System.Threading.Tasks.Task:FromResult 1))))) (.Result (f))")]
    [InlineData("(define-async (f) (define (lazy-seq x) x) (lazy-seq (await (System.Threading.Tasks.Task:FromResult 1)))) (.Result (f))")]
    [InlineData("(define-async (f lazy-seq) (lazy-seq (await (System.Threading.Tasks.Task:FromResult 1)))) (.Result (f (lambda (x) x)))")]
    public void AnAwaitIsFoundWhereTheCodeItselfHidesAForm(string source) => Assert.Equal("1", Eval(source));
}
