namespace Lispish.Tests;

/// <summary>The forms from before 0.5.0 are refused, with what to write, but where the code keeps them.</summary>
[TestClass(DisableParallelization = true)]
public class RefusedOldFormTests
{
    private const string CommonLisp = "(require lispish.common-lisp)\n";

    private static EvalException Fails(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
    }

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private static string Fixed(string source) =>
        Fix.Apply(source, Assert.Single(Fails(source).Diagnostic.Fixes).Edits);

    [Theory]
    [InlineData("(define x 1)", "(def x 1)")]
    [InlineData("(define (f a b) (+ a b))", "(defn f [a b] (+ a b))")]
    [InlineData("(define (f) 1)", "(defn f [] 1)")]
    [InlineData("(define ( f\n          a ) \"doc\"\n  a)", "(defn  f\n          [a ] \"doc\"\n  a)")]
    [InlineData("(lisp/define x 1)", "(lisp/def x 1)")]
    [InlineData("(define-async (f a) a)", "(defn-async f [a] a)")]
    [InlineData("(lambda (a b) (+ a b))", "(fn [a b] (+ a b))")]
    [InlineData("(lambda [a] a)", "(fn [a] a)")]
    [InlineData("(async-lambda (a) a)", "(fn-async [a] a)")]
    [InlineData("(=> x (+ x 1))", "(fn [x] (+ x 1))")]
    [InlineData("(=> (a b) a)", "(fn [a b] a)")]
    [InlineData("(=> [a] a)", "(fn [a] a)")]
    public void AnOldFormIsRefusedWithAFixThatWritesTheNewOne(string source, string corrected)
    {
        Assert.Equal("Old form", Fails(source).Diagnostic.Title);
        Assert.Equal(corrected, Fixed(source));
    }

    [Theory]
    [InlineData("(let (x 1) x)", "(let [x 1] x)")]
    [InlineData("(let () 1)", "(let [] 1)")]
    [InlineData("(fn (x) x)", "(fn [x] x)")]
    [InlineData("(fn () 1)", "(fn [] 1)")]
    [InlineData("(fn-async (x) x)", "(fn-async [x] x)")]
    [InlineData("(defn f (a &optional (b 2)) a)", "(defn f [a &optional (b 2)] a)")]
    [InlineData("(defn f () 1)", "(defn f [] 1)")]
    [InlineData("(defn-async f () 1)", "(defn-async f [] 1)")]
    [InlineData("(defmacro m (a) a)", "(defmacro m [a] a)")]
    [InlineData("(defmacro m () 1)", "(defmacro m [] 1)")]
    [InlineData("(defmacro m [(a b)] a)", "(defmacro m [[a b]] a)")]
    [InlineData("(defrecord p (x y))", "(defrecord p [x y])")]
    [InlineData("(defrecord p ())", "(defrecord p [])")]
    [InlineData("(defexception E ())", "(defexception E [])")]
    [InlineData("(defclass C (method M (this) Int32 1))", "(defclass C (method M [this] Int32 1))")]
    [InlineData("(defclass C (constructor () 1))", "(defclass C (constructor [] 1))")]
    [InlineData("(definterface I (M (this) Int32))", "(definterface I (M [this] Int32))")]
    [InlineData("(def o (reify (:implements System.IDisposable (Dispose (this) nil))))",
        "(def o (reify (:implements System.IDisposable (Dispose [this] nil))))")]
    [InlineData("(defprotocol P (show (x)))", "(defprotocol P (show [x]))")]
    [InlineData("(defprotocol P (show [x])) (defrecord r [a]) (extend r P (show (x) x))",
        "(defprotocol P (show [x])) (defrecord r [a]) (extend r P (show [x] x))")]
    [InlineData("(defgeneric g (x))", "(defgeneric g [x])")]
    [InlineData("(defgeneric g [x]) (defmethod g (x) x)", "(defgeneric g [x]) (defmethod g [x] x)")]
    [InlineData("(dotimes (i 3) i)", "(dotimes [i 3] i)")]
    [InlineData("(doseq (x [1]) x)", "(doseq [x [1]] x)")]
    [InlineData("(if-let (x 1) x 2)", "(if-let [x 1] x 2)")]
    [InlineData("(when-let (x 1) x)", "(when-let [x 1] x)")]
    [InlineData("(def c (chan 1)) (doseq-chan (x c) x)", "(def c (chan 1)) (doseq-chan [x c] x)")]
    [InlineData("(using (r (new System.IO.MemoryStream)) r)", "(using [r (new System.IO.MemoryStream)] r)")]
    [InlineData("(fstr (:each (x [1 2]) x))", "(fstr (:each [x [1 2]] x))")]
    [InlineData("($ (x 1) \"{x}\")", "($ [x 1] \"{x}\")")]
    [InlineData("(def c (chan 1)) (select ((>! c 1) (v) v))", "(def c (chan 1)) (select ((>! c 1) [v] v))")]
    [InlineData("(defpattern pos (n) n)", "(defpattern pos [n] n)")]
    [InlineData("(defserver s (init () 0))", "(defserver s (init [] 0))")]
    public void AListWhereNamesAreBoundIsRefusedWithAFixThatWritesAVector(string source, string corrected)
    {
        Assert.Equal("List where a vector goes", Fails(source).Diagnostic.Title);
        Assert.Equal(corrected, Fixed(source));
    }

    // As `lispish check` words them, which names the form that was written and not what it expands to.
    [Theory]
    [InlineData("(def c (chan 1)) (select ((>! c 1) (v) v))", "select")]
    [InlineData("(defpattern pos (n) n)", "defpattern")]
    [InlineData("(defserver s (init () 0))", "defserver")]
    public void TheErrorOfALibraryMacroNamesIt(string source, string form) =>
        Assert.StartsWith($"{form}: names are bound in a vector", Fails(source).Message);

    [Theory]
    [InlineData("(let ((x 1) (y 2)) x)", "let", "(let [x 1 y 2] x)")]
    [InlineData("(using ((r (new System.IO.MemoryStream))) r)", "using", "(using [r (new System.IO.MemoryStream)] r)")]
    public void NamesAndValuesInPairsAreWrittenInOneVector(string source, string form, string corrected)
    {
        Assert.Equal($"{form} takes names and values in one vector", Fails(source).Diagnostic.Title);
        Assert.Equal(corrected, Fixed(source));
    }

    // Where the code at the place of the error is not what was refused, there is nothing safe to edit.
    [Theory]
    [InlineData("(defmacro m [] `(define x 1)) (m)")]
    [InlineData("(defmacro m [] `(lambda (a) a)) (m)")]
    [InlineData("(defmacro m [] `(let (a 1) a)) (m)")]
    [InlineData("(defmacro m [] `(fn () 1)) (m)")]
    [InlineData("(defmacro m [& names] `(fn (~@names) 1)) (m)")]
    [InlineData("($ \"{(let (a 1) a)}\")")]
    [InlineData("($ \"{(lambda (a) a)}\")")]
    public void WhatATemplateOrAStringWroteIsRefusedWithoutAFix(string source)
    {
        var error = Fails(source);

        Assert.Matches("^(Old form|List where a vector goes)", error.Diagnostic.Title);
        Assert.Empty(error.Diagnostic.Fixes);
    }

    [Theory]
    [InlineData("(defmacro m [p] `(fn ~p 1)) (m ())")]
    [InlineData("(defmacro m [p] `(fn ~p 1)) (m (a))")]
    [InlineData("(macroexpand '(=> x x))")]
    [InlineData("(-> 1 (=> x x))")]
    public void WhatIsPassedToAMacroKeepsTheRefusal(string source) => Fails(source);

    // Code that was built has no place, so is taken as it is.
    [Theory]
    [InlineData("(defmacro m [] (list 'fn (list) 1)) ((m))", "1")]
    [InlineData("(defmacro m [] (list 'let (list 'x 1) 'x)) (m)", "1")]
    public void CodeThatWasBuiltMayBindInLists(string source, string result) => Assert.Equal(result, Eval(source));

    [Theory]
    [InlineData("(defn => [a b] (+ a b)) (=> 1 2)", "3")]
    [InlineData("(defmacro define-async [a] a) (define-async 1)", "1")]
    public void AProgramsOwnMeaningOfAnOldNameIsCalled(string source, string result) =>
        Assert.Equal(result, Eval(source));

    [Theory]
    [InlineData("(define x 1) x", "1")]
    [InlineData("(define (f a) a) (f 1)", "1")]
    [InlineData("((lambda (a) a) 1)", "1")]
    [InlineData("((=> x x) 1)", "1")]
    [InlineData("(let (x 1) x)", "1")]
    [InlineData("((fn () 1))", "1")]
    [InlineData("($ (x 1) \"{x}\")", "\"1\"")]
    [InlineData("($ \"{(let (a 1) a)}\")", "\"1\"")]
    [InlineData("($ \"{#\\\\a}\")", "\"a\"")]
    public void TheCommonLispReaderKeepsTheOldForms(string source, string result) =>
        Assert.Equal(result, Eval(CommonLisp + source));

    [Theory]
    [InlineData("(def v #(1 (2)))", "(def v [1 (2)])", "Old vector")]
    [InlineData("(def v #())", "(def v [])", "Old vector")]
    [InlineData("(def c #\\a)", "(def c \\a)", "Old character")]
    [InlineData("(def c #\\space)", "(def c \\space)", "Old character")]
    [InlineData("(def c #\\()", "(def c \\()", "Old character")]
    public void OldLiteralsDoNotRead(string source, string corrected, string title)
    {
        var error = Assert.Throws<ParseException>(() => Parser.ParseAll(source));
        error.Code = new SourceText(null, source);

        Assert.Equal(title, error.Diagnostic.Title);
        Assert.Equal(corrected, Fix.Apply(source, Assert.Single(error.Diagnostic.Fixes).Edits));
    }

    [Fact]
    public void OldLiteralsReadAsCommonLisp() => Assert.Equal("[1 \\a]", Eval(CommonLisp + "#(1 #\\a)"));

    [Theory]
    [InlineData("($ \"{#(1 2)}\")")]
    [InlineData("($ \"{#\\\\a}\")")]
    public void OldLiteralsInAStringSayWhatToWrite(string source) =>
        Assert.Contains("is written", Fails(source).Message);

    [Theory]
    [InlineData("(define x 1)")]
    [InlineData("(fn (x) x)")]
    public void AHostCannotEvaluateThemThroughParse(string source)
    {
        using var evaluator = new Evaluator();

        Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse(source)));
    }

    // Each names a macro or function that is never run, so only checking the text can find it.
    [Theory]
    [InlineData("(defn f [] (define x 1) x)")]
    [InlineData("(defn f [] (=> x x))")]
    [InlineData("(defn f [] (dotimes (i 3) i))")]
    [InlineData("(defn f [] (fstr (:each (x [1]) x)))")]
    [InlineData("(defn f [] ($ (x 1) \"{x}\"))")]
    public void CheckFindsThemWithoutRunningThem(string source)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "a.lsp");
            File.WriteAllText(file, source);
            var errors = new StringWriter();

            Assert.Equal(1, Check.Run(file, new StringWriter(), errors));
            Assert.Contains("Write it as:", errors.ToString());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    // An await among the values has the bindings rebuilt, which must leave them a vector.
    [Theory]
    [InlineData("(let [x (await (System.Threading.Tasks.Task:FromResult 1)) y x] (+ x y))", "2")]
    [InlineData("(defrecord r [a]) (defprotocol p (g [v])) "
        + "(extend r (await (System.Threading.Tasks.Task:FromResult p)) (g [v] 2)) (g (r 1))", "2")]
    public void AVectorStaysOneWhenItsValuesAreAwaited(string source, string result)
    {
        using var evaluator = new Evaluator();

        Assert.Equal(result, evaluator.EvalAll(source).ToSyntax());
    }

    // Writing the new name would call what the program has by it, so the built-in one is named in full.
    [Theory]
    [InlineData("(defn apply-it [fn xs] (map (lambda (y) (fn y)) xs)) (apply-it inc [1])",
        "(defn apply-it [fn xs] (map (lisp/fn [y] (fn y)) xs)) (apply-it inc [1])")]
    [InlineData("(def def 1) (define x def)", "(def def 1) (lisp/def x def)")]
    [InlineData("(defn defn [] 1) (define (f) (defn))", "(defn defn [] 1) (lisp/defn f [] (defn))")]
    [InlineData("(let [fn inc] (map (=> x (fn x)) [1]))", "(let [fn inc] (map (lisp/fn [x] (fn x)) [1]))")]
    [InlineData("(def fn-async 1) (async-lambda (x) x)", "(def fn-async 1) (lisp/fn-async [x] x)")]
    public void TheFixNamesTheBuiltInFormWhereTheProgramHasTakenItsName(string source, string corrected)
    {
        Assert.Equal(corrected, Fixed(source));
        Assert.Contains(": write lisp/", Fails(source).Message);
    }

    // What an earlier evaluation defined is not in the text of this one.
    [Fact]
    public void TheFixKnowsWhatTheSessionHasDefined()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(def fn 1)");

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(lambda (x) x)"));

        Assert.Equal("(lisp/fn [x] x)", Fix.Apply("(lambda (x) x)", Assert.Single(error.Diagnostic.Fixes).Edits));
    }

    [Theory]
    [InlineData("(def c #\\ )", "(def c \\space)")]
    [InlineData("(def c #\\\n)", "(def c \\newline)")]
    [InlineData("(def c #\\\t)", "(def c \\tab)")]
    [InlineData("(def c #\\\r)", "(def c \\return)")]
    public void AnOldCharacterThatIsWhitespaceIsWrittenWithItsName(string source, string corrected)
    {
        var error = Assert.Throws<ParseException>(() => Parser.ParseAll(source));
        error.Code = new SourceText(null, source);

        var fixedText = Fix.Apply(source, Assert.Single(error.Diagnostic.Fixes).Edits);

        Assert.Equal(corrected, fixedText);
        Assert.Contains(corrected[7..^1], error.Message);
        Parser.ParseAll(fixedText);
    }

    [Theory]
    [InlineData("(defmacro m [[a (b c)]] a)", "(defmacro m [[a [b c]]] a)")]
    [InlineData("(defmacro m [[[a (b)]]] a)", "(defmacro m [[[a [b]]]] a)")]
    [InlineData("(defmacro m (a (b (c d))) a)", "(defmacro m [a [b [c d]]] a)")]
    [InlineData("(defmacro m [x & (y z)] x)", "(defmacro m [x & [y z]] x)")]
    public void AListAtAnyDepthOfAMacrosParametersIsRefused(string source, string corrected)
    {
        Assert.Equal("List where a vector goes", Fails(source).Diagnostic.Title);
        Assert.Equal(corrected, Fixed(source));
    }

    [Theory]
    [InlineData("($ [a] \"{a}\")", "$: a has no value")]
    [InlineData("($ [a 1 b] \"{a}\")", "$: b has no value")]
    public void InterpolationNeedsAValueForEachName(string source, string message) =>
        Assert.StartsWith(message, Fails(source).Message);
}
