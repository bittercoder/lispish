using Lispish;

namespace Lispish.Tests;

public class RecordSequenceTests : IDisposable
{
    private readonly System.Collections.Generic.List<Evaluator> _made = [];

    public void Dispose()
    {
        foreach (var evaluator in _made) evaluator.Dispose();
    }

    private const string Definitions = """
        (defrecord range-seq (from to))
        (defmethod empty? ((r range-seq)) (>= (range-seq-from r) (range-seq-to r)))
        (defmethod first ((r range-seq)) (if (empty? r) nil (range-seq-from r)))
        (defmethod rest ((r range-seq))
          (if (empty? r) '() (range-seq (+ (range-seq-from r) 1) (range-seq-to r))))
        (define (square n) (* n n))
        (defrecord plain (a))
        """;

    private Evaluator Load(string definitions, int maxDepth = 100)
    {
        var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        foreach (var expression in Parser.ParseAll(definitions)) evaluator.Eval(expression);
        _made.Add(evaluator);
        return evaluator;
    }

    private string Eval(string source, int maxDepth = 100)
    {
        var evaluator = Load(Definitions, maxDepth);
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(first (range-seq 0 3))", "0")]
    [InlineData("(car (range-seq 0 3))", "0")]
    [InlineData("(rest (range-seq 0 3))", "(1 2)")]
    [InlineData("(cdr (range-seq 0 3))", "(1 2)")]
    [InlineData("(empty? (range-seq 0 0))", "true")]
    [InlineData("(take 3 (map square (range-seq 0 1000000)))", "(0 1 4)")]
    [InlineData("(cons -1 (range-seq 0 3))", "(-1 0 1 2)")]
    [InlineData("(first (rest (cons -1 (range-seq 0 3))))", "0")]
    [InlineData("(drop 2 (range-seq 0 4))", "(2 3)")]
    [InlineData("(filter (lambda (n) (> n 1)) (range-seq 0 4))", "(2 3)")]
    [InlineData("(lazy-seq (range-seq 0 2))", "(0 1)")]
    [InlineData("(list (range-seq 0 2) (range-seq 0 0))", "((0 1) ())")]
    [InlineData("(plain (range-seq 0 2))", "#<plain :a (0 1)>")]
    public void RecordSequences(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(= (range-seq 0 3) '(0 1 2))", "true")]
    [InlineData("(= '(0 1 2) (range-seq 0 3))", "true")]
    [InlineData("(= (range-seq 0 3) (lazy-seq '(0 1 2)))", "true")]
    [InlineData("(= (range-seq 0 3) (cons 0 (range-seq 1 3)))", "true")]
    [InlineData("(= (range-seq 5 5) (range-seq 9 2))", "true")] // different fields, same (no) items
    [InlineData("(= (range-seq 0 3) '(0 1))", "false")]
    [InlineData("(= (range-seq 0 0) nil)", "false")]
    [InlineData("(equals (range-seq 0 2) '(0 1))", "true")]
    [InlineData("(equals (list (range-seq 0 2)) '((0 1)))", "true")]
    [InlineData("(equals '((0 1)) (list (range-seq 0 2)))", "true")]
    [InlineData("(equals (plain (range-seq 0 2)) (plain '(0 1)))", "true")]
    [InlineData("(equals (range-seq 0 2) (plain 1))", "false")]
    [InlineData("(equals (plain 1) (range-seq 0 2))", "false")]
    // another record sequence with the same items is equal
    [InlineData("""
        (defrecord one (x))
        (defmethod empty? ((o one)) false)
        (defmethod first ((o one)) (one-x o))
        (defmethod rest ((o one)) nil)
        (= (one 0) (range-seq 0 1))
        """, "true")]
    public void TheyCompareByTheirContents(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(= (range-seq 0 1) (plain 1))", "=: cannot compare (0) with #<plain :a 1>")]
    [InlineData("(= (range-seq 0 1) 0)", "=: cannot compare (0) with 0")]
    [InlineData("(= (plain 1) '(1))", "=: cannot compare #<plain :a 1> with (1)")]
    public void ComparingDifferentKinds_IsAnError(string source, string message) => Fails(message, source);

    [Fact]
    public void EqualValues_HaveEqualHashCodes()
    {
        var evaluator = Load(Definitions);
        var record = evaluator.Eval(Parser.Parse("(list (range-seq 0 2))"));
        var plain = evaluator.Eval(Parser.Parse("'((0 1))"));

        Assert.True(record.Equals(plain));
        Assert.True(plain.Equals(record));
        Assert.Equal(record.GetHashCode(), plain.GetHashCode());
    }

    [Fact]
    public void ARecordsHashCode_DoesNotChangeWhenItBecomesASequence()
    {
        var evaluator = Load("(defrecord r ()) (define x (r))");
        var value = evaluator.Eval(Parser.Parse("x"));
        var before = value.GetHashCode();
        foreach (var e in Parser.ParseAll(
                     "(defmethod empty? ((a r)) true) (defmethod first ((a r)) nil) (defmethod rest ((a r)) nil)"))
            evaluator.Eval(e);

        Assert.Equal(before, value.GetHashCode());
    }

    [Fact]
    public void ARecordBecomesASequence_OnceItHasAllThreeMethods()
    {
        var evaluator = Load("""
            (defrecord r ())
            (define x (r))
            (defmethod empty? ((a r)) true)
            (defmethod first ((a r)) nil)
            """);
        string Run(string source) => evaluator.Eval(Parser.Parse(source)).ToSyntax();

        Assert.Equal(("#<r>", "false"), (Run("x"), Run("(equals x '())")));
        Run("(defmethod rest ((a r)) nil)");
        Assert.Equal(("()", "true"), (Run("x"), Run("(equals x '())")));
    }

    [Fact]
    public void ANonSequenceRecord_IsRejectedByCons() =>
        Fails("cons: expected a list, got #<plain :a 1>", "(cons 0 (plain 1))");

    [Theory]
    [InlineData("(first (plain 1))", "first: expected a list, got #<plain :a 1>")]
    [InlineData("(car 1)", "first: expected a list, got 1")]
    [InlineData("(rest (range-seq 0 1) 2)", "rest takes exactly one argument")]
    [InlineData("(defmethod first ((x list)) 1)", "defmethod: the built-in method of first for list cannot be replaced")]
    [InlineData("(defmethod car ((x nil)) 1)", "defmethod: the built-in method of first for nil cannot be replaced")]
    [InlineData("(defmethod empty? ((x lazy-seq)) 1)", "defmethod: the built-in method of empty? for lazy-seq cannot be replaced")]
    public void Rejects(string source, string message) => Fails(message, source);

    [Theory]
    // other types may be given methods, but that does not make them sequences
    [InlineData("(defmethod first ((n int)) n) (first 5)", "5")]
    [InlineData("(defmethod first (x) 'any) (list (first 5) (first '(1)) (first nil))", "(any 1 nil)")]
    public void MethodsForOtherTypes(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void OtherTypesAreNeverSequences() => Fails("cons: expected a list, got 5", """
        (defmethod empty? (x) true)
        (defmethod first (x) nil)
        (defmethod rest (x) nil)
        (cons 0 5)
        """);

    [Theory]
    [InlineData("(rest (bad))")]
    [InlineData("(cdr (bad))")]
    [InlineData("(take 2 (bad))")]
    [InlineData("(map rest (list (bad)))")]
    [InlineData("(equals (bad) '(1 2))")]
    [InlineData("(forward (bad))")] // through a tail call
    public void ARestMethodMustReturnASequence(string use)
    {
        var error = Assert.Throws<EvalException>(() =>
        {
            var text = Eval("""
                (defrecord bad ())
                (defmethod empty? ((b bad)) false)
                (defmethod first ((b bad)) 1)
                (defmethod rest ((b bad)) 5)
                (define (forward x) (rest x))
                """ + use);
            Assert.Fail(text);
        });

        Assert.Equal("rest: a method must return a sequence or nil, got 5", error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(rest (r))", "nil")]
    [InlineData("(take 5 (r))", "(1)")]
    public void ARestMethodMayReturnNil(string use, string expected) => Assert.Equal(expected, Eval("""
        (defrecord r ())
        (defmethod empty? ((a r)) false)
        (defmethod first ((a r)) 1)
        (defmethod rest ((a r)) nil)
        """ + use));

    [Fact]
    public void WalkingALongSequence_DoesNotNest() => Assert.Equal("(99999)", Eval(
        "(take 1 (drop 99999 (range-seq 0 100000)))", maxDepth: 5));

    [Fact]
    public void ComparingLongSequences_DoesNotNest() => Assert.Equal("true", Eval(
        "(= (range-seq 0 100000) (range-seq 0 100000))", maxDepth: 5));

    [Fact]
    public void RestMethodsInTailPosition_DoNotNest() => Assert.Equal("(2)", Eval("""
        (defrecord skip (n))
        (defmethod rest ((s skip)) (if (= (skip-n s) 0) '(2) (rest (skip (- (skip-n s) 1)))))
        (rest (skip 100000))
        """, maxDepth: 1));

    [Fact]
    public void ALongSequence_IsPrintedUpToTheLimit() => Assert.Equal(
        $"({string.Join(' ', Enumerable.Range(0, 100))} ...)", Eval("(range-seq 0 1000000)"));

    [Fact]
    public void EndlessNesting_IsCutShortWhenPrinted() => Assert.Equal(
        new string('(', 10) + "..." + new string(')', 10), Eval(Deeper + "(deeper)"));

    private const string Deeper = """
        (defrecord deeper ())
        (defmethod empty? ((d deeper)) false)
        (defmethod first ((d deeper)) (deeper))
        (defmethod rest ((d deeper)) nil)
        """;

    [Fact]
    public void EndlessNesting_IsReportedWhenCompared() =>
        Fails("Sequences are nested too deeply to compare", Deeper + "(= (deeper) (deeper))");

    [Theory]
    // each method needs itself again, by way of C#
    [InlineData("(defmethod empty? ((a r)) (+ 1 (empty? a)))", "(empty? (r))")]
    [InlineData("(defmethod empty? ((a r)) (= a '()))", "(= (r) '())")]
    [InlineData("(defmethod empty? ((a r)) (equals (list a) '(())))", "(equals (r) '())")]
    [InlineData("(defmethod empty? ((a r)) (first (take 1 a)))", "(first (take 1 (r)))")]
    [InlineData("(defmethod empty? ((a r)) (first (map empty? (list a))))", "(empty? (r))")]
    public void UnboundedRecursionThroughMethods_IsReportedNotCrashed(string empty, string use) => Fails(
        "Call depth exceeded 100",
        $"(defrecord r ()) (defmethod first ((a r)) 1) (defmethod rest ((a r)) nil) {empty} {use}");

    [Theory]
    [InlineData("(= (r) '())")]
    [InlineData("(take 1 (r))")]
    public void TheDefaultDepthLimit_IsReportedEvenOnASmallStack(string use)
    {
        var evaluator = Load("""
            (defrecord r ())
            (defmethod empty? ((a r)) (equals a '()))
            (defmethod first ((a r)) 1)
            (defmethod rest ((a r)) nil)
            """, maxDepth: 1_000_000);
        EvalException? error = null;
        var thread = new Thread(
            () => error = Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse(use)).ToSyntax()),
            maxStackSize: 1024 * 1024);
        thread.Start();
        thread.Join();

        Assert.StartsWith("The stack is full after ", error?.Detail);
    }

    [Theory]
    [InlineData("(r)")]
    [InlineData("(+ 1 (r))")]
    public void FailingMethods_DoNotRecurseWhileDescribingTheError(string use)
    {
        // the error message shows the record, which runs the failing method again
        var evaluator = Load("""
            (defrecord r ())
            (defmethod empty? ((a r)) (+ 1 a))
            (defmethod first ((a r)) 1)
            (defmethod rest ((a r)) nil)
            """);

        var error = Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse(use)).ToSyntax());
        Assert.StartsWith("+: not a number", error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Fact]
    public void ShadowingTheNames_DoesNotChangeWhatASequenceIs() => Assert.Equal("(1)", Eval("""
        (defrecord once (x))
        (defmethod empty? ((o once)) (= (once-x o) nil))
        (defmethod first ((o once)) (once-x o))
        (defmethod rest ((o once)) (if (once-x o) (once nil) nil))
        (define r (once 1))
        (define first 1)
        (define (rest x) x)
        (defgeneric empty? (x))
        r
        """));
}
