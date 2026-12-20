using Lispish;

namespace Lispish.Tests;

public class ProtocolTests : IDisposable
{
    private readonly System.Collections.Generic.List<Evaluator> _made = [];

    public void Dispose()
    {
        foreach (var evaluator in _made) evaluator.Dispose();
    }

    private const string Definitions = """
        (defrecord circle (radius))
        (defrecord countdown (n))
        (defprotocol shape
          (area (s))
          (scale (s factor)))
        """;

    private const string CircleShape = """
        (extend circle shape
          (area (s)      (* 3 (circle-radius s) (circle-radius s)))
          (scale (s by)  (circle (* by (circle-radius s)))))
        """;

    private const string CountdownSeq = """
        (extend countdown seq
          (empty? (c) (= (countdown-n c) 0))
          (first (c) (countdown-n c))
          (rest (c) (countdown (- (countdown-n c) 1))))
        """;

    private Evaluator Load()
    {
        var evaluator = new Evaluator { MaxCallDepth = 100 };
        foreach (var expression in Parser.ParseAll(Definitions)) evaluator.Eval(expression);
        _made.Add(evaluator);
        return evaluator;
    }

    private static string Eval(Evaluator evaluator, string source)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private string Eval(string source) => Eval(Load(), source);

    private void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(defprotocol p (f (x)))", "p")]
    [InlineData("shape", "#<protocol shape>")]
    [InlineData("seq", "#<protocol seq>")]
    [InlineData("area", "#<generic area>")]
    [InlineData("(= shape shape)", "true")]
    [InlineData("(= shape seq)", "false")]
    [InlineData(CircleShape + "(area (circle 2))", "12")]
    [InlineData(CircleShape + "(scale (circle 2) 3)", "#<circle :radius 6>")]
    [InlineData("(extend circle shape (scale (s f) 'b) (area (s) 'a))", "circle")] // in any order
    [InlineData("(extend int shape (area (n) n) (scale (n f) (* n f))) (list (area 2) (scale 2 5))", "(2 10)")]
    [InlineData("(extend nil shape (area (n) 0) (scale (n f) n)) (area nil)", "0")]
    // protocol functions are ordinary generic functions
    [InlineData("(defmethod area ((s int)) 'by-method) (area 1)", "by-method")]
    [InlineData(CircleShape + "(defmethod area ((s circle)) 'replaced) (area (circle 1))", "replaced")]
    // extend replaces, and specialises only the first parameter
    [InlineData(CircleShape + "(extend circle shape (area (s) 'again) (scale (s f) f)) (list (area (circle 1)) (scale (circle 1) :any))", "(again :any)")]
    [InlineData("(defprotocol marker) (satisfies? marker 1)", "true")]
    public void Protocols(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(satisfies? shape (circle 1))", "false")]
    [InlineData(CircleShape + "(satisfies? shape (circle 1))", "true")]
    [InlineData(CircleShape + "(satisfies? shape 1)", "false")]
    [InlineData("(defmethod area ((s circle)) 1) (satisfies? shape (circle 1))", "false")]
    [InlineData("(defmethod area ((s circle)) 1) (defmethod scale ((s circle) (f int)) 1) (satisfies? shape (circle 1))", "true")]
    // only the first position matters
    [InlineData("(defmethod area (s) 1) (defmethod scale (s (f circle)) 1) (satisfies? shape :anything)", "true")]
    [InlineData("(map (lambda (x) (satisfies? seq x)) (list '() '(1) (lazy-seq nil) (cons 1 (lazy-seq nil)) nil 1 \"a\" (circle 1)))",
        "(true true true true true false false false)")]
    [InlineData("(satisfies? seq (countdown 1))", "false")]
    [InlineData(CountdownSeq + "(satisfies? seq (countdown 1))", "true")]
    // only records can become sequences
    [InlineData("(defmethod empty? (x) true) (defmethod first (x) nil) (defmethod rest (x) nil) (list (satisfies? seq 1) (satisfies? seq (circle 1)))", "(false true)")]
    public void Satisfies(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(countdown 3)", "(3 2 1)")]
    [InlineData("(cons 4 (countdown 3))", "(4 3 2 1)")]
    [InlineData("(take 2 (countdown 3))", "(3 2)")]
    [InlineData("(= (countdown 2) '(2 1))", "true")]
    public void ExtendingSeq_MakesASequence(string source, string expected) =>
        Assert.Equal(expected, Eval(CountdownSeq + source));

    [Theory]
    [InlineData("(defprotocol)", "defprotocol expects (defprotocol name (function (parameter...))...)")]
    [InlineData("(defprotocol 1)", "defprotocol: expected a symbol to name the protocol, got 1")]
    [InlineData("(defprotocol p f)", "defprotocol: expected (function (parameter...)), got f")]
    [InlineData("(defprotocol p (f))", "defprotocol: expected (function (parameter...)), got (f)")]
    [InlineData("(defprotocol p (f (x) 1))", "defprotocol: expected (function (parameter...)), got (f (x) 1)")]
    [InlineData("(defprotocol p (1 (x)))", "defprotocol: expected (function (parameter...)), got (1 (x))")]
    [InlineData("(defprotocol p (f ()))", "defprotocol: f needs at least one parameter")]
    [InlineData("(defprotocol p (f (1)))", "defprotocol: parameters must be symbols, got 1")]
    [InlineData("(defprotocol p (f (x x)))", "defprotocol: duplicate parameter: x")]
    [InlineData("(defprotocol p (f (x)) (f (y)))", "defprotocol: duplicate function: f")]
    [InlineData("(defprotocol p (p (x)))", "defprotocol: a function cannot have the same name as the protocol: p")]
    [InlineData("(defprotocol p (area (x)))", "defprotocol: area is already a generic function")]
    [InlineData("(defprotocol p (first (x)))", "defprotocol: first is already a generic function")]
    [InlineData("(defprotocol p (car (x)))", "defprotocol: car is already a generic function")]
    [InlineData("(defprotocol shape (area (x)))", "defprotocol: area is already a generic function")]
    [InlineData("(extend circle)", "extend expects (extend type protocol (function (parameter...) body...)...)")]
    [InlineData("(extend square shape)", "extend: unknown type: square")]
    [InlineData("(extend circle area)", "extend: expected a protocol, got area")]
    [InlineData("(extend circle nothing)", "Unbound symbol: nothing")]
    [InlineData("(extend circle shape area)", "extend: expected (function (parameter...) body...), got area")]
    [InlineData("(extend circle shape (area (s)))", "extend: expected (function (parameter...) body...), got (area (s))")]
    [InlineData("(extend circle shape (area (s) 1))", "extend: circle is missing scale from protocol shape")]
    [InlineData("(extend circle shape)", "extend: circle is missing area, scale from protocol shape")]
    [InlineData("(extend circle shape (area (s) 1) (scale (s f) 1) (other (s) 1))", "extend: other is not a function of protocol shape")]
    [InlineData("(extend circle shape (area (s) 1) (area (s) 2) (scale (s f) 1))", "extend: duplicate function: area")]
    [InlineData("(extend circle shape (area (s t) 1) (scale (s f) 1))", "extend: area takes 1 parameter(s) but the method has 2")]
    [InlineData("(extend circle shape (area ((s circle)) 1) (scale (s f) 1))", "extend: parameters must be symbols, got (s circle)")]
    [InlineData("(extend circle shape (area (s) 1) (scale (s s) 1))", "extend: duplicate parameter: s")]
    [InlineData("(extend countdown seq (empty? (c) true) (car (c) 1) (rest (c) nil))", "extend: car is not a function of protocol seq")]
    [InlineData("(extend list seq (empty? (c) true) (first (c) 1) (rest (c) nil))", "extend: the built-in method of empty? for list cannot be replaced")]
    [InlineData("(extend int seq (empty? (c) true) (first (c) 1) (rest (c) nil))", "extend: only records can be made sequences, not int")]
    [InlineData("(satisfies? shape)", "satisfies? takes exactly two arguments")]
    [InlineData("(satisfies? 1 2)", "satisfies?: expected a protocol, got 1")]
    public void Rejects(string source, string message) => Fails(message, source);

    [Fact]
    public void AFailedExtend_AddsNoMethods()
    {
        var evaluator = Load();
        // the first method is fine, the second has the wrong number of parameters
        Assert.Throws<EvalException>(() => Eval(evaluator, "(extend circle shape (area (s) 1) (scale (s) 1))"));

        var error = Assert.Throws<EvalException>(() => Eval(evaluator, "(area (circle 1))"));
        Assert.Equal("area: no method for argument types (circle)", error.Detail);
    }

    [Fact]
    public void AFailedDefprotocol_DefinesNothing()
    {
        var evaluator = Load();
        Assert.Throws<EvalException>(() => Eval(evaluator, "(defprotocol p (fine (x)) (area (x)))"));

        foreach (var name in new[] { "p", "fine" })
            Assert.Equal($"Unbound symbol: {name}",
                Assert.Throws<EvalException>(() => Eval(evaluator, name)).Detail);
    }

    [Fact]
    public void ExtendUsesTheProtocolsFunctions_EvenWhenTheNamesAreShadowed() => Assert.Equal("1", Eval("""
        (define original area)
        (define (area x) 'shadow)
        (extend circle shape (area (s) 1) (scale (s f) 2))
        (original (circle 1))
        """));
}
