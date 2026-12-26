using Lispish;

namespace Lispish.Tests;

/// <summary>The opt-in Common Lisp layer: <c>#'f</c> in the reader, and the lispish.common-lisp module.</summary>
[TestClass(DisableParallelization = true)]
public class CommonLispTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(map #'inc '(1 2))", "(2 3)")]
    [InlineData("(apply #'+ '(1 2))", "3")]
    [InlineData("'#'f", "f")]
    public void ASharpQuoteReadsAsTheFunctionItself(string source, string expected) => Assert.Equal(expected, Eval(source));

    // Every form after the first is run in the same evaluator, after the module is required.
    private static string Cl(string source, string names = "")
    {
        var refer = names.Length == 0 ? "" : $" :refer ({names})";
        return Eval($"(require lispish.common-lisp{refer})\n{source}");
    }

    [Fact]
    public void TheModuleShipsWithTheLanguageAndIsRequiredByName() => Assert.Equal("true", Cl("t", "t"));

    [Fact]
    public void TheModuleIsAlsoRequiredByItsFileName() =>
        Assert.Equal("true", Eval("(require lispish.common-lisp :as cl) cl/t"));

    [Theory]
    [InlineData("(let ((a 1) (b 2)) (+ a b))", "3")]
    [InlineData("(let () 5)", "5")]
    [InlineData("(let (a) a)", "nil")]
    [InlineData("(let ((a 1) b) (list a b))", "(1 nil)")]
    [InlineData("(let ((a 1) (b 2)) (let ((a b) (b a)) (list a b)))", "(2 1)")] // in parallel
    [InlineData("(let* ((a 1) (b (+ a 1))) (list a b))", "(1 2)")]
    [InlineData("(let ((a 1)) (let ((b 2)) (+ a b)))", "3")]
    public void LetTakesNestedBindings(string source, string expected) => Assert.Equal(expected, Cl(source, "let let*"));

    [Theory]
    [InlineData("(cond ((= 1 2) 'a) ((= 1 1) 'b))", "b")]
    [InlineData("(cond (nil 1) (t 2))", "2")]
    [InlineData("(cond ((+ 1 1)))", "2")]
    [InlineData("(cond ((= 1 1) 1 2 3))", "3")]
    [InlineData("(cond (false 1))", "nil")]
    [InlineData("(cond)", "nil")]
    public void CondTakesClauses(string source, string expected) => Assert.Equal(expected, Cl(source, "cond t"));

    [Theory]
    [InlineData("(define n 0) (loop (when (> n 2) (return :caught)) (set! n (+ n 1)) (try (return 1) (catch System.Exception e 2)))", "1")]
    [InlineData("(loop for x in '(1 2 3) do (try (when (> x 1) (return x)) (catch System.Exception e nil)))", "2")]
    [InlineData("(dotimes (i 3 :done) (try (return i) (catch (or System.ArgumentException System.Exception) e 9)))", "0")]
    [InlineData("(define n 0) (define m 0) (list (loop repeat 2 do (try (return 1) (catch System.Exception e 2) (finally (set! n 5)))) n)", "(1 5)")]
    [InlineData("(define-async (f) (dotimes (i 3 :done) (try (await (System.Threading.Tasks.Task:Delay 1)) (return 1) (catch System.Exception e 9)))) (.Result (f))", "1")]
    public void ACatchOfAnyExceptionLetsReturnThrough(string source, string expected) =>
        Assert.Equal(expected, Cl(source, "loop return dotimes"));

    [Theory]
    [InlineData(":allocation :class", "defclass: slot x: :allocation :class is not supported, as every slot belongs to an instance")]
    [InlineData(":initfrom 1", "defclass: slot x: unknown slot option :initfrom")]
    [InlineData(":initform", "defclass: slot x: :initform has no value")]
    [InlineData(":reader a :reader b", "defclass: slot x: :reader is given twice")]
    public void ASlotOptionThatWouldBeIgnoredIsAnError(string options, string message)
    {
        var error = Assert.ThrowsAny<Exception>(() => Cl($"(defclass p () ((x {options})))", "defclass"));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void ASlotMayDeclareItsTypeAndThatItBelongsToTheInstance() =>
        Assert.Equal("\"a\"", Cl(
            "(defclass p () ((x :type integer :allocation :instance :initform \"a\" :reader px))) (px (make-instance 'p))",
            "defclass make-instance"));

    // As in Common Lisp, a :writer is called with the new value and then the object.
    [Fact]
    public void ASlotWriterTakesTheValueThenTheObject() =>
        Assert.Equal("(5 5)", Cl(
            "(defclass point () ((x :reader point-x :writer move-x :initarg :x))) (defparameter p (make-instance 'point :x 1)) (list (move-x 5 p) (point-x p))",
            "defclass make-instance defparameter"));

    [Fact]
    public void WithoutTheModuleLetAndCondAreLispishs() =>
        Assert.Equal("(3 2)", Eval("(list (let (a 1 b 2) (+ a b)) (cond false 1 :else 2))"));

    // A template means what its names did where it was written, which here is Common Lisp's let.
    [Theory]
    [InlineData("(defmacro two () `(let ((a# 1) (b# 2)) (+ a# b#))) (two)")]
    [InlineData("(defmacro two () `(lisp/let (a# 1 b# 2) (+ a# b#))) (two)")]
    public void ATemplateMeansTheLetThatWasMeantWhereItWasWritten(string source) =>
        Assert.Equal("3", Cl(source, "let"));

    private const string Everything =
        "t let let* cond defun defparameter defvar setf mapcar funcall equal eql 1+ 1- evenp oddp remove-if remove-if-not every "
        + "butlast member union intersection set-difference adjoin concatenate expt pi log null length";

    [Theory]
    // defun, defparameter, defvar, setf
    [InlineData("(defun add (a b) (+ a b)) (add 1 2)", "3")]
    [InlineData("(defun f (x) \"a docstring\" (* x 2)) (f 4)", "8")]
    [InlineData("(defun g (a &optional (b 10)) (+ a b)) (list (g 1) (g 1 2))", "(11 3)")]
    [InlineData("(defun h (&key name (age 3)) (list name age)) (h :name 1)", "(1 3)")]
    [InlineData("(defun r (a &rest more) more) (r 1 2 3)", "(2 3)")]
    [InlineData("(defparameter *x* 5) *x*", "5")]
    [InlineData("(defparameter *x* 5) (defparameter *x* 6) *x*", "6")]
    [InlineData("(defvar *y* 1) (defvar *y* 2) *y*", "1")]
    [InlineData("(defvar *y*) (defvar *y* 2) *y*", "2")]
    [InlineData("(defvar *z* 1) (setf *z* 9) *z*", "9")]
    [InlineData("(defparameter *a* 1) (defparameter *b* 2) (setf *a* 10 *b* 20) (list *a* *b*)", "(10 20)")]
    [InlineData("(let ((v 10)) (setf v 2) v)", "2")]
    [InlineData("(define sb (new System.Text.StringBuilder)) (setf (.Capacity sb) 100) (.Capacity sb)", "100")]
    // t, mapcar, funcall, equality, arithmetic helpers
    [InlineData("(if t 1 2)", "1")]
    [InlineData("(mapcar #'1+ '(1 2 3))", "(2 3 4)")]
    [InlineData("(mapcar #'+ '(1 2) '(10 20))", "(11 22)")]
    [InlineData("(funcall #'+ 1 2)", "3")]
    [InlineData("(funcall (lambda (x) (* x x)) 3)", "9")]
    [InlineData("(list (equal '(1 (2)) '(1 (2))) (eql 3 3.0) (eql 3 3) (equal \"a\" \"a\") (eql nil nil))", "(true false true true true)")]
    [InlineData("(list (1+ 5) (1- 5))", "(6 4)")]
    [InlineData("(list (evenp 2) (oddp 2))", "(true false)")]
    // sequences and sets
    [InlineData("(remove-if-not #'evenp '(1 2 3 4))", "(2 4)")]
    [InlineData("(remove-if #'evenp '(1 2 3 4))", "(1 3)")]
    [InlineData("(list (every #'evenp '(2 4)) (every #'evenp '(2 3)) (every #'< '(1 2) '(2 3)))", "(true false true)")]
    [InlineData("(list (butlast '(1 2 3)) (butlast '(1 2 3) 2) (butlast '(1)))", "((1 2) (1) ())")]
    [InlineData("(list (member 2 '(1 2 3)) (member 9 '(1 2)))", "((2 3) nil)")]
    [InlineData("(union '(1 2 3) '(3 4))", "(1 2 3 4)")]
    [InlineData("(intersection '(1 2 3) '(2 3 4))", "(2 3)")]
    [InlineData("(set-difference '(1 2 3) '(2))", "(1 3)")]
    [InlineData("(list (adjoin 1 '(2 3)) (adjoin 2 '(2 3)))", "((1 2 3) (2 3))")]
    [InlineData("(concatenate 'string \"ab\" \"cd\")", "\"abcd\"")]
    [InlineData("(concatenate 'list '(1) '(2 3))", "(1 2 3)")]
    [InlineData("(list (length '(1 2 3)) (null nil) (null '(1)))", "(3 true false)")]
    [InlineData("(list (null '()) (null 0) (null \"\"))", "(true false false)")]
    // numbers
    [InlineData("(expt 2 10)", "1024")]
    [InlineData("(expt 2 100)", "1267650600228229401496703205376N")]
    [InlineData("(expt 2 -1)", "1/2")]
    [InlineData("(expt 2 0.5)", "1.4142135623730951")]
    [InlineData("(list (> pi 3.14) (< pi 3.15))", "(true true)")]
    [InlineData("(list (log 1) (log 8 2) (log 100 10))", "(0.0 3.0 2.0)")]
    // together
    [InlineData("(defun fact (n) (cond ((= n 0) 1) (t (* n (fact (- n 1)))))) (fact 5)", "120")]
    [InlineData("(let ((a 1)) (cond ((> a 5) 'big) ((> a 0) 'small) (t 'negative)))", "small")]
    [InlineData("(defparameter *nums* '(1 2 3 4 5 6)) (mapcar (lambda (x) (* x x)) (remove-if-not #'evenp *nums*))", "(4 16 36)")]
    public void TheTutorialsFormsGiveWhatCommonLispGives(string source, string expected) =>
        Assert.Equal(expected, Cl(source, Everything));

    private const string Hashes = Everything + " make-hash-table gethash";

    [Theory]
    [InlineData("(defparameter *m* (make-hash-table)) (setf (gethash 'a *m*) 1) (gethash 'a *m*)", "1")]
    [InlineData("(defparameter *m* (make-hash-table)) (gethash 'd *m*)", "nil")]
    [InlineData("(defparameter *m* (make-hash-table)) (gethash 'd *m* :none)", ":none")]
    [InlineData("(defparameter *m* (make-hash-table :test 'equal)) (setf (gethash \"k\" *m*) 2) (gethash \"k\" *m*)", "2")]
    [InlineData("(defparameter *m* (make-hash-table)) (setf (gethash 'a *m*) 1) (setf (gethash 'a *m*) 5) (count *m*)", "1")]
    [InlineData("(defparameter *m* (make-hash-table)) (setf (gethash 'a *m*) 1 (gethash 'b *m*) 2) (list (gethash 'a *m*) (gethash 'b *m*))", "(1 2)")]
    [InlineData("(defparameter *m* (make-hash-table)) (setf (gethash 'a *m*) nil) (gethash 'a *m* :d)", "nil")]
    [InlineData("(define sb (new System.Text.StringBuilder)) (setf (.Capacity sb) 100) (.Capacity sb)", "100")]
    public void HashTablesAreDictionaries(string source, string expected) =>
        Assert.Equal(expected, Cl(source, Hashes));

    private const string Values = Hashes + " values multiple-value-bind";

    [Theory]
    [InlineData("(multiple-value-bind (x y) (values 1 2) (list y x))", "(2 1)")]
    [InlineData("(multiple-value-bind (x y z) (values 1 2) (list x y z))", "(1 2 nil)")]
    [InlineData("(multiple-value-bind (x) (values 1 2 3) x)", "1")]
    [InlineData("(multiple-value-bind (x y) 5 (list x y))", "(5 nil)")]
    [InlineData("(multiple-value-bind (x y) (values) (list x y))", "(nil nil)")]
    [InlineData("(+ 1 (values 5))", "6")]
    [InlineData("(multiple-value-bind (a) (values 1 2) (multiple-value-bind (b) (values 3 4) (list a b)))", "(1 3)")]
    [InlineData("(defun two () (values 1 2)) (multiple-value-bind (a b) (two) (+ a b))", "3")]
    [InlineData("(defparameter *m* (make-hash-table)) (setf (gethash 'a *m*) 1) (multiple-value-bind (v found) (gethash 'a *m*) (list v found))", "(1 true)")]
    [InlineData("(defparameter *m* (make-hash-table)) (multiple-value-bind (v found) (gethash 'd *m*) (list v found))", "(nil false)")]
    [InlineData("(defparameter *m* (make-hash-table)) (setf (gethash 'a *m*) nil) (multiple-value-bind (v found) (gethash 'a *m*) (list v found))", "(nil true)")]
    [InlineData("(defparameter *m* (make-hash-table)) (multiple-value-bind (v found) (gethash 'd *m* 7) (list v found))", "(7 false)")]
    public void ValuesAreBoundByMultipleValueBind(string source, string expected) =>
        Assert.Equal(expected, Cl(source, Values));

    private const string Types = Values + " typecase typep type-of intern";

    [Theory]
    [InlineData("(typecase 1 (string :string) (integer :int))", ":int")]
    [InlineData("(typecase \"a\" (string :string) (integer :int))", ":string")]
    [InlineData("(typecase 'a (string :string) (symbol :symbol))", ":symbol")]
    [InlineData("(typecase 1.5 (integer :int) (float :float))", ":float")]
    [InlineData("(typecase '(1) (null :null) (list :list))", ":list")]
    [InlineData("(typecase nil (null :null) (list :list))", ":null")]
    [InlineData("(typecase 1/2 (integer :int) (rational :ratio) (number :number))", ":ratio")]
    [InlineData("(typecase 5 (string :string) (t :other))", ":other")]
    [InlineData("(typecase 5 (string :string) (otherwise :other))", ":other")]
    [InlineData("(typecase 5 (string :string))", "nil")]
    [InlineData("(typecase 5 ((or string integer) :either))", ":either")]
    [InlineData("(typecase 5 (integer 1 2 3))", "3")]
    [InlineData("(list (typep 1 'integer) (typep 1 'number) (typep 1 'string) (typep \"a\" 'string) (typep nil 'null) (typep 'a 'symbol))", "(true true false true true true)")]
    [InlineData("(typep 1 't)", "true")]
    [InlineData("(typep 1 t)", "true")]
    [InlineData("(list (type-of 1) (type-of \"a\") (type-of 'a) (type-of 1.5) (type-of nil) (type-of '(1)) (type-of :k))", "(integer string symbol float null list keyword)")]
    [InlineData("(defrecord point (x y)) (list (typep (point 1 2) 'point) (typep 1 'point) (type-of (point 1 2)))", "(true false point)")]
    [InlineData("(list (intern \"aaa\") (equal (intern \"aaa\") 'aaa) (symbol? (intern \"x\")))", "(aaa true true)")]
    public void TypecaseAndTypepUseCommonLispTypeNames(string source, string expected) =>
        Assert.Equal(expected, Cl(source, Types));

    [Theory]
    [InlineData("(defmacro m (a &body b) `(list ,a ,@b)) (m 1 2 3)", "(1 2 3)")]
    [InlineData("(define (f a &body b) (list a b)) (f 1 2 3)", "(1 (2 3))")]
    public void BodyIsASynonymForTheRestMarker(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(define (f & items) (count items)) (f nil false)", "2")]
    [InlineData("(define (f & items) (count items)) (f nil)", "1")]
    [InlineData("(count (list nil false))", "2")]
    [InlineData("(count (list nil))", "1")]
    public void CountOfAListHoldingNilAndFalse(string source, string expected) => Assert.Equal(expected, Eval(source));

    private const string Loops = Types + " dolist";

    [Theory]
    [InlineData("(define s 0) (dolist (x '(1 2 3)) (set! s (+ s x))) s", "6")]
    [InlineData("(define s 0) (dolist (x '(1 2 3) (* s 10)) (set! s (+ s x)))", "60")]
    [InlineData("(dolist (x '(1 2 3)) x)", "nil")]
    [InlineData("(dolist (x nil 'done))", "done")]
    [InlineData("(define s 0) (dotimes (i 4) (set! s (+ s i))) s", "6")]
    [InlineData("(define s 0) (dotimes (i 4 (* s 2)) (set! s (+ s i)))", "12")]
    [InlineData("(dotimes (i 3) i)", "nil")]
    public void DolistAndDotimesTakeAResultForm(string source, string expected) =>
        Assert.Equal(expected, Cl(source, Loops));

    private const string Structs = Loops + " defstruct defparameter";

    [Theory]
    [InlineData("(defstruct dog name breed age) (dog-name (make-dog :name \"rover\" :breed \"collie\" :age 5))", "\"rover\"")]
    [InlineData("(defstruct dog name breed age) (dog-age (make-dog :age 5 :name \"rover\"))", "5")]
    [InlineData("(defstruct dog name breed age) (dog-breed (make-dog :name \"rover\"))", "nil")]
    [InlineData("(defstruct dog name breed age) (list (dog-p (make-dog)) (dog-p 1))", "(true false)")]
    [InlineData("(defstruct dog name (age 3)) (list (dog-age (make-dog)) (dog-age (make-dog :age 9)))", "(3 9)")]
    [InlineData("(defstruct dog name) (defparameter *r* (make-dog :name \"r\")) (typep *r* 'dog)", "true")]
    public void DefstructMakesARecordWithKeywordConstructor(string source, string expected) =>
        Assert.Equal(expected, Cl(source, Structs));

    private const string LoopNames = Structs + " loop return evenp";

    [Theory]
    [InlineData("(loop for x in '(1 2 3) collect (* x x))", "(1 4 9)")]
    [InlineData("(loop :for x :in '(1 2 3) :collect x)", "(1 2 3)")]
    [InlineData("(loop :for x :across \"abc\" :collect x)", "(#\\a #\\b #\\c)")]
    [InlineData("(loop for i from 1 to 5 sum i)", "15")]
    [InlineData("(loop for i from 0 below 3 collect i)", "(0 1 2)")]
    [InlineData("(loop for i from 0 to 10 by 5 collect i)", "(0 5 10)")]
    [InlineData("(loop for i downfrom 3 to 1 collect i)", "(3 2 1)")]
    [InlineData("(loop for i from 3 downto 1 collect i)", "(3 2 1)")]
    [InlineData("(loop for x = 1 then (* x 2) repeat 5 collect x)", "(1 2 4 8 16)")]
    [InlineData("(loop for x in '(1 2 3 4) count (evenp x))", "2")]
    [InlineData("(loop for x in '(1 2) append (list x x))", "(1 1 2 2)")]
    [InlineData("(loop for i from 1 while (< i 4) collect i)", "(1 2 3)")]
    [InlineData("(loop for i from 1 until (> i 3) collect i)", "(1 2 3)")]
    [InlineData("(define s 0) (loop for x in '(1 2 3) do (set! s (+ s x))) s", "6")]
    [InlineData("(loop for x in '(1 2 3) sum x finally (return 99))", "99")]
    [InlineData("(loop for x in '(1 2 3) do (when (> x 1) (return x)))", "2")]
    [InlineData("(loop for x in '(1 2 3) when (> x 1) return x)", "2")]
    [InlineData("(loop repeat 3 collect 1)", "(1 1 1)")]
    [InlineData("(loop for x in '(1 2 3 4) when (evenp x) collect x)", "(2 4)")]
    [InlineData("(loop for x in '(1 2 3 4) unless (evenp x) collect x)", "(1 3)")]
    [InlineData("(loop for x in '(1 2 3) for y in '(a b) collect (list x y))", "((1 a) (2 b))")]
    [InlineData("(loop with k = 10 for x in '(1 2) collect (+ x k))", "(11 12)")]
    [InlineData("(loop for x in '(1 2))", "nil")]
    [InlineData("(loop (return 5))", "5")]
    [InlineData("(loop (return))", "nil")]
    [InlineData("(define n 0) (loop (set! n (+ n 1)) (when (> n 3) (return n)))", "4")]
    [InlineData("(loop for x in '(1 2) collect (loop for y in '(a b) do (return y)))", "(a a)")]
    [InlineData("(loop for i from 1 to 3 do (when (= i 2) (return 'two)) finally (return 'none))", "two")]
    [InlineData("(define out nil) (loop for i from 1 to 2 do (set! out (cons i out)) finally (set! out (cons 'end out))) out", "(end 2 1)")]
    public void LoopCoversTheExtendedSyntax(string source, string expected) =>
        Assert.Equal(expected, Cl(source, LoopNames));

    [Fact]
    public void LoopRejectsAClauseItDoesNotKnow() =>
        Assert.Contains("loop: unknown clause frobnicate",
            Assert.Throws<EvalException>(() => Cl("(loop frobnicate 1)", LoopNames)).Message);

    private const string ArrayNames = "t elt aref make-array vector-push-extend concatenate setf defparameter length typep";

    [Theory]
    [InlineData("(elt '(a b c) 1)", "b")]
    [InlineData("(elt \"Apple\" 0)", "#\\A")]
    [InlineData("(elt #(1 2 3) 2)", "3")]
    [InlineData("(elt (make-array 3 :initial-contents '(7 8 9)) 1)", "8")]
    [InlineData("(aref #(1 2 3) 0)", "1")]
    [InlineData("(aref (make-array '(2 2) :initial-element 5) 1 1)", "5")]
    [InlineData("(aref (make-array (list 2 2 2)) 1 1 1)", "0")] // the default element is 0
    [InlineData("(aref (make-array 3) 2)", "0")]
    [InlineData("(aref (make-array '(2 2) :initial-contents '((1 2) (3 4))) 1 0)", "3")]
    [InlineData("(aref (make-array '(2) :initial-element 'unset) 1)", "unset")]
    [InlineData("(length (make-array 3))", "3")]
    [InlineData("(length (make-array '(2 3)))", "6")]
    [InlineData("(.Rank (make-array '(2 3 4)))", "3")]
    public void ElementsAreReadByEltAndAref(string source, string expected) =>
        Assert.Equal(expected, Cl(source, ArrayNames));

    [Theory]
    [InlineData("(defparameter a (make-array '(2 2))) (setf (aref a 1 0) 9) (list (aref a 1 0) (aref a 0 0))", "(9 0)")]
    [InlineData("(defparameter a (make-array 3)) (setf (elt a 1) 'x) (aref a 1)", "x")]
    [InlineData("(defparameter a (make-array 3)) (setf (aref a 0) 1 (aref a 2) 3) (list (aref a 0) (aref a 1) (aref a 2))", "(1 0 3)")]
    [InlineData("(defparameter v (make-array '(3) :initial-contents '(1 2 3) :adjustable t :fill-pointer t)) (setf (aref v 0) 5) (aref v 0)", "5")]
    public void AnElementIsSetWithSetf(string source, string expected) => Assert.Equal(expected, Cl(source, ArrayNames));

    [Theory]
    [InlineData("(defparameter v (make-array '(3) :initial-contents '(1 2 3) :adjustable t :fill-pointer t)) (vector-push-extend 4 v) (list (length v) (aref v 3))", "(4 4)")]
    [InlineData("(defparameter v (make-array 0 :adjustable t :fill-pointer t)) (vector-push-extend 'a v) (vector-push-extend 'b v) (length v)", "2")]
    [InlineData("(defparameter v (make-array '(3) :initial-contents '(1 2 3) :adjustable t :fill-pointer t)) (vector-push-extend 4 v)", "3")] // the index it went to
    [InlineData("(length (make-array 2 :adjustable t))", "2")]
    [InlineData("(.IsGenericType (.GetType (make-array 2 :fill-pointer t)))", "true")]
    public void AnAdjustableArrayIsAList(string source, string expected) => Assert.Equal(expected, Cl(source, ArrayNames));

    [Theory]
    [InlineData("(concatenate 'vector #(1 2 3) #(4 5 6))", "#(1 2 3 4 5 6)")]
    [InlineData("(concatenate 'vector '(1 2) #(3))", "#(1 2 3)")]
    [InlineData("(concatenate 'vector)", "#()")]
    [InlineData("(typep #(1) 'vector)", "true")]
    [InlineData("(typep #(1) 'sequence)", "true")]
    public void ConcatenateMakesAVector(string source, string expected) => Assert.Equal(expected, Cl(source, ArrayNames));

    [Fact]
    public void AVectorCannotBeSet() =>
        Assert.Contains("immutable", Assert.Throws<EvalException>(() => Cl("(setf (aref #(1 2) 0) 9)", ArrayNames)).Message);

    private const string ClassNames = "defclass make-instance setf defparameter t";

    private const string Point =
        "(defclass point () ((x :accessor point-x :initarg :x :initform 0 :documentation \"the x\") " +
        "(y :accessor point-y :initarg :y :initform 5)) (:documentation \"a point\")) ";

    [Theory]
    [InlineData("(point-x (make-instance 'point :x 3))", "3")]
    [InlineData("(point-y (make-instance 'point :x 3))", "5")]
    [InlineData("(point-x (make-instance 'point))", "0")]
    [InlineData("(defparameter p (make-instance 'point)) (setf (point-x p) 9) (list (point-x p) (point-y p))", "(9 5)")]
    [InlineData("(defparameter p (make-instance 'point)) (setf (point-x p) 9)", "9")]
    public void ASlotIsReadAndSetThroughItsAccessor(string source, string expected) =>
        Assert.Equal(expected, Cl(Point + source, ClassNames));

    [Fact]
    public void ASubclassHasTheSlotsOfItsSuperclass() =>
        Assert.Equal("(1 2)", Cl(Point + "(defclass point3 (point) ((z :accessor point-z :initarg :z))) " +
            "(defparameter p (make-instance 'point3 :x 1 :z 2)) (list (point-x p) (point-z p))", ClassNames));

    [Fact]
    public void AClassWithNoSlotsIsMade() =>
        Assert.Equal("true", Cl("(defclass empty () nil) (not (nil? (make-instance 'empty)))", ClassNames));

    [Fact]
    public void AnInitformIsEvaluatedForEachInstance() =>
        Assert.Equal("(2 1)", Cl("(defparameter n 0) (defclass counter () ((id :accessor id :initform (do (set! n (+ n 1)) n)))) " +
            "(defparameter a (make-instance 'counter)) (defparameter b (make-instance 'counter)) (list (id b) (id a))", ClassNames));

    [Fact]
    public void ADashedNameIsAValidClassName() =>
        Assert.Equal("\"HumanPowered\"", Cl("(defclass human-powered () nil) (.Name (.GetType (make-instance 'human-powered)))", ClassNames));

    private const string MethodNames = ClassNames + " defmethod describe defvar let";

    [Fact]
    public void ADefmethodOnACoreGenericAddsToIt() =>
        Assert.Equal("(true true false)", Cl("(defmethod number? ((x keyword)) true) (list (number? :a) (number? 1) (number? \"s\"))", "defmethod"));

    [Fact]
    public void ADefmethodOnACoreGenericCanSpecialiseOnARecordAndCommonLispTypeNames() =>
        Assert.Equal("(true false true false)", Cl("(defrecord box (n)) (defmethod empty? ((b box)) (= (box-n b) 0)) " +
            "(defmethod number? ((x character)) true) " +
            "(list (empty? (box 0)) (empty? (box 1)) (number? #\\a) (number? \"s\"))", "defmethod"));

    [Fact]
    public void ACoreGenericKeepsItsOwnMethodsWhenTheModuleAddsOne() =>
        Assert.Equal("(true true false true)", Cl("(defmethod empty? ((x keyword)) true) (list (empty? (list)) (empty? (vector)) (empty? (vector 1)) (empty? :a))", "defmethod"));

    [Fact]
    public void ANameThatIsNotACoreGenericGetsTheModulesOwnGeneric() =>
        Assert.Equal("(\"int\" \"any\" true)", Cl("(defmethod kind ((x integer)) \"int\") (defmethod kind (x) \"any\") (defmethod number? ((x keyword)) true) " +
            "(list (kind 1) (kind \"s\") (number? :k))", "defmethod"));

    [Fact]
    public void ADefmethodOnACoreGenericWithAClassOfTheModuleIsRejected() =>
        Assert.Contains("number?", Assert.Throws<EvalException>(() =>
            Cl("(defclass shape () nil) (defmethod number? ((x shape)) true)", "defmethod defclass")).Message);

    private const string Shapes =
        "(defclass shape () ((name :accessor shape-name :initarg :name :initform \"shape\"))) " +
        "(defclass square (shape) ((side :accessor side :initarg :side))) " +
        "(defclass cube (square) nil) ";

    [Theory]
    [InlineData("(defmethod area ((s square)) (* (side s) (side s))) (area (make-instance 'square :side 3))", "9")]
    [InlineData("(defmethod area ((s square)) (* (side s) (side s))) (area (make-instance 'cube :side 4))", "16")]
    [InlineData("(defmethod label ((s shape)) \"shape\") (defmethod label ((s square)) \"square\") (list (label (make-instance 'shape)) (label (make-instance 'cube)))", "(\"shape\" \"square\")")]
    [InlineData("(defmethod label (x) \"any\") (defmethod label ((x integer)) \"int\") (defmethod label ((x shape)) \"shape\") (list (label 1) (label \"s\") (label (make-instance 'shape)))", "(\"int\" \"any\" \"shape\")")]
    [InlineData("(defmethod joined ((a shape) (b integer)) \"si\") (defmethod joined ((a shape) b) \"s_\") (list (joined (make-instance 'shape) 1) (joined (make-instance 'shape) \"x\"))", "(\"si\" \"s_\")")]
    [InlineData("(defmethod area ((s square)) 1) (defmethod area ((s square)) 2) (area (make-instance 'square))", "2")]
    [InlineData("(defmethod scale ((s square) &rest more) (count more)) (scale (make-instance 'square) 1 2 3)", "3")]
    public void AMethodMakesItsGenericAndIsChosenByClass(string source, string expected) =>
        Assert.Equal(expected, Cl(Shapes + source, MethodNames));

    [Fact]
    public void NoApplicableMethodIsAnError() =>
        Assert.Contains("no applicable method", Assert.Throws<EvalException>(() =>
            Cl(Shapes + "(defmethod area ((s square)) 1) (area (make-instance 'shape))", MethodNames)).Message);

    [Fact]
    public void BeforeAndAfterMethodsRunAroundThePrimaryMethod() =>
        Assert.Equal("(\"result\" (before-square before-shape primary after-shape after-square))", Cl(Shapes +
            "(defvar log (list)) (defmethod go-on ((s shape)) (set! log (concat log (list 'primary))) \"result\") " +
            "(defmethod go-on :before ((s shape)) (set! log (concat log (list 'before-shape)))) " +
            "(defmethod go-on :before ((s square)) (set! log (concat log (list 'before-square)))) " +
            "(defmethod go-on :after ((s shape)) (set! log (concat log (list 'after-shape)))) " +
            "(defmethod go-on :after ((s square)) (set! log (concat log (list 'after-square)))) " +
            "(list (go-on (make-instance 'square)) log)", MethodNames));

    [Fact]
    public void SlotValueReadsAndSetfWritesASlotByName() =>
        Assert.Equal("(3 9 \"shape\")", Cl(Shapes +
            "(defparameter s (make-instance 'cube :side 3)) (defparameter before (slot-value s 'side)) " +
            "(setf (slot-value s 'side) 9) (list before (slot-value s 'side) (slot-value s 'name))", MethodNames + " slot-value"));

    [Fact]
    public void SlotValueOfAMissingSlotIsAnError() =>
        Assert.Contains("no slot", Assert.Throws<EvalException>(() =>
            Cl(Shapes + "(slot-value (make-instance 'shape) 'nope)", MethodNames + " slot-value")).Message);

    [Fact]
    public void DefaultInitargsFillInWhatMakeInstanceIsNotGiven() =>
        Assert.Equal("(5 7 3 \"shape\")", Cl(
            "(defclass shape () ((name :accessor shape-name :initarg :name :initform \"shape\"))) " +
            "(defclass square (shape) ((side :accessor side :initarg :side)) (:default-initargs :side 5)) " +
            "(defclass cube (square) nil (:default-initargs :side 7)) " +
            "(list (side (make-instance 'square)) (side (make-instance 'cube)) (side (make-instance 'square :side 3)) (shape-name (make-instance 'cube)))", MethodNames));

    [Fact]
    public void TypepReadsSatisfies() =>
        Assert.Equal("(true false true)", Cl(
            "(defun big-p (n) (> n 100)) (list (typep 500 '(satisfies big-p)) (typep 5 '(satisfies big-p)) (typep 5 '(and integer (not (satisfies big-p)))))",
            MethodNames + " defun typep"));

    [Fact]
    public void AroundMethodsWrapTheOthersThroughCallNextMethod() =>
        Assert.Equal("(\"result\" (around-square-in around-shape-in before primary after around-shape-out around-square-out))", Cl(Shapes +
            "(defvar log (list)) (define (note x) (set! log (concat log (list x)))) " +
            "(defmethod go-on ((s shape)) (note 'primary) \"result\") " +
            "(defmethod go-on :before ((s shape)) (note 'before)) " +
            "(defmethod go-on :after ((s shape)) (note 'after)) " +
            "(defmethod go-on :around ((s shape)) (note 'around-shape-in) (let ((r (call-next-method))) (note 'around-shape-out) r)) " +
            "(defmethod go-on :around ((s square)) (note 'around-square-in) (let ((r (call-next-method))) (note 'around-square-out) r)) " +
            "(list (go-on (make-instance 'square)) log)", MethodNames));

    [Fact]
    public void AnAroundMethodMayReplaceTheResultOrSkipTheRest() =>
        Assert.Equal("(20 \"skipped\")", Cl(Shapes +
            "(defmethod size ((s shape)) 10) (defmethod size :around ((s shape)) (* 2 (call-next-method))) " +
            "(defmethod skip ((s shape)) \"no\") (defmethod skip :around ((s shape)) \"skipped\") " +
            "(list (size (make-instance 'shape)) (skip (make-instance 'shape)))", MethodNames));

    [Fact]
    public void APrimaryMethodReachesLessSpecificOnesAndNextMethodPTells() =>
        Assert.Equal("((square shape) true false)", Cl(Shapes +
            "(defmethod kind ((s shape)) (list 'shape)) " +
            "(defmethod kind ((s square)) (cons 'square (call-next-method))) " +
            "(defmethod has-next ((s shape)) (next-method-p)) (defmethod has-next ((s square)) (next-method-p)) " +
            "(list (kind (make-instance 'square)) (has-next (make-instance 'square)) (has-next (make-instance 'shape)))", MethodNames));

    [Fact]
    public void CallNextMethodCanBeGivenNewArguments() =>
        Assert.Equal("11", Cl(Shapes +
            "(defmethod add ((s shape) n) n) (defmethod add ((s square) n) (call-next-method s (+ n 1))) " +
            "(add (make-instance 'square) 10)", MethodNames));

    [Fact]
    public void AnAfterMethodOfInitializeInstanceRunsAfterConstruction() =>
        Assert.Equal("(4 2)", Cl(Shapes +
            "(defclass boxed (shape) ((count :accessor boxed-count :initarg :count) (twice :accessor boxed-twice))) " +
            "(defmethod initialize-instance :after ((b boxed) &rest args) (setf (boxed-twice b) (* 2 (boxed-count b)))) " +
            "(defparameter b (make-instance 'boxed :count 2)) (list (boxed-twice b) (boxed-count b))", MethodNames));

    [Fact]
    public void InitializeInstanceMethodsApplyToSubclasses() =>
        Assert.Equal("7", Cl(Shapes +
            "(defmethod initialize-instance :after ((s shape) &rest args) (setf (shape-name s) 7)) " +
            "(shape-name (make-instance 'cube))", MethodNames));

    [Fact]
    public void DescribePrintsAClassAndItsSlots()
    {
        var saved = Console.Out;
        var output = new StringWriter();
        Console.SetOut(output);
        try { Cl(Shapes + "(describe 'cube) (describe (make-instance 'square :side 2))", MethodNames); }
        finally { Console.SetOut(saved); }
        var text = output.ToString();
        Assert.Contains("cube", text);
        Assert.Contains("square", text);
        Assert.Contains("side", text);
        Assert.Contains("name", text);
    }

    [Theory]
    [InlineData("(dolist (x '(1 2 3)) (when (> x 1) (return x)))", "2")]
    [InlineData("(dolist (x '(1 2 3) 'done) (when (> x 5) (return x)))", "done")]
    [InlineData("(dolist (x '(1 2 3)) (return))", "nil")]
    [InlineData("(dotimes (i 10) (when (> i 3) (return i)))", "4")]
    [InlineData("(dotimes (i 3 'done) (when (> i 5) (return i)))", "done")]
    public void DolistEstablishesANilBlock(string source, string expected) =>
        Assert.Equal(expected, Cl(source, "dolist dotimes return"));

    [Theory]
    [InlineData("(typep 1 '(not string))", "true")]
    [InlineData("(typep 1 '(not integer))", "false")]
    [InlineData("(typep 2 '(member 1 2 3))", "true")]
    [InlineData("(typep 5 '(member 1 2 3))", "false")]
    [InlineData("(typep 5 '(integer 0 10))", "true")]
    [InlineData("(typep 11 '(integer 0 10))", "false")]
    [InlineData("(typep 11 '(integer 0 *))", "true")]
    [InlineData("(typep -1 '(integer * 10))", "true")]
    [InlineData("(typep \"a\" '(integer 0 10))", "false")]
    public void TypepHandlesCompoundSpecifiers(string source, string expected) =>
        Assert.Equal(expected, Cl(source, "typep evenp t"));

    [Fact]
    public void TypepRejectsAnUnknownCompoundSpecifier()
    {
        var e = Assert.ThrowsAny<Exception>(() => Cl("(typep 1 '(frobnicate 1))", "typep"));
        Assert.Contains("frobnicate", e.Message);
        Assert.ThrowsAny<Exception>(() => Cl("(typep 1 '(satisfies evenp))", "typep"));
    }

    [Theory]
    [InlineData("(a-x (make-instance 'b))", "7")]
    [InlineData("(a-x (make-instance 'b :x 3))", "3")]
    [InlineData("(.Length (.GetProperties (.GetType (make-instance 'b))))", "2")]
    public void ClassRedeclaringAnInheritedSlotDoesNotHideIt(string use, string expected) =>
        Assert.Equal(expected, Cl("(defclass a () ((x :initarg :x :accessor a-x))) (defclass b (a) ((x :initform 7) (y))) " + use,
            "defclass make-instance"));
}
