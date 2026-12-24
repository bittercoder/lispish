using Lispish;

namespace Lispish.Tests;

public class GenericFunctionTests
{
    private const string Definitions = """
        (defrecord circle (radius))
        (defrecord rect (width height))
        (defgeneric area (shape))
        (defmethod area ((s circle)) (* 3 (circle-radius s) (circle-radius s)))
        (defmethod area ((s rect)) (* (rect-width s) (rect-height s)))
        (defgeneric collide (a b))
        (defmethod collide ((a circle) (b rect)) 'circle-rect)
        (defmethod collide (a b) 'other)
        (defgeneric kind (x))
        """;

    private static string Eval(string source, int maxDepth = 100)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Definitions + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(get (flow/map inc :drop-if kind) :kind)", ":stage")]
    [InlineData("(get (flow/distinct :by kind) :kind)", ":stage")]
    [InlineData("(defgeneric g (a))", "g")]
    [InlineData("(defmethod kind (x) 1)", "kind")]
    [InlineData("(area (circle 2))", "12")]
    [InlineData("(area (rect 2 5))", "10")]
    [InlineData("(collide (circle 1) (rect 1 1))", "circle-rect")]
    [InlineData("(collide (rect 1 1) (circle 1))", "other")] // every argument counts
    [InlineData("(collide (circle 1) (circle 1))", "other")]
    [InlineData("(collide 1 2)", "other")]
    [InlineData("(defmethod kind (x) (define y x) (list y y)) (kind 1)", "(1 1)")]
    [InlineData("(defgeneric none ()) (defmethod none () 'ran) (none)", "ran")]
    [InlineData("(define n 10) (defmethod kind (x) (+ x n)) (kind 1)", "11")]
    public void Dispatch(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("1b", "byte")]
    [InlineData("1", "int")]
    [InlineData("1N", "bigint")]
    [InlineData("1M", "decimal")]
    [InlineData("1/2", "ratio")]
    [InlineData("1f", "float")]
    [InlineData("1.0", "double")]
    [InlineData("\"a\"", "string")]
    [InlineData("#\\a", "char")]
    [InlineData("'a", "symbol")]
    [InlineData(":a", "keyword")]
    [InlineData("true", "boolean")]
    [InlineData("nil", "nil")]
    [InlineData("'()", "list")]
    [InlineData("'(1)", "list")]
    [InlineData("(lazy-seq nil)", "lazy-seq")]
    [InlineData("(cons 1 (lazy-seq nil))", "lazy-seq")]
    [InlineData("first", "function")]
    [InlineData("(lambda () 1)", "function")]
    [InlineData("area", "function")]
    [InlineData("circle", "function")]
    public void BuiltInTypes_CanSpecialise(string value, string type)
    {
        string[] types =
        [
            "byte", "int", "bigint", "decimal", "ratio", "float", "double", "string", "char", "symbol", "keyword",
            "boolean", "nil", "list", "lazy-seq", "function"
        ];
        var methods = string.Concat(types.Select(t => $"(defmethod kind ((x {t})) '{t})"));

        Assert.Equal(type, Eval($"{methods} (kind {value})"));
    }

    [Theory]
    // the first position where only one of two methods is specialised decides
    [InlineData("(1 1)", "left")]
    [InlineData("(1 :a)", "left")]
    [InlineData("(:a 1)", "right")]
    public void TheLeftmostSpecialisedParameterWins(string arguments, string expected)
    {
        const string methods = """
            (defgeneric pick (a b))
            (defmethod pick (a (b int)) 'right)
            (defmethod pick ((a int) b) 'left)
            """;

        Assert.Equal(expected, Eval($"{methods} (pick {arguments[1..^1]})"));
    }

    [Fact]
    public void AMoreSpecialisedMethod_WinsWhateverTheDefinitionOrder() => Assert.Equal("(both first-only none)", Eval("""
        (defgeneric pick (a b))
        (defmethod pick ((a int) (b int)) 'both)
        (defmethod pick (a b) 'none)
        (defmethod pick ((a int) b) 'first-only)
        (list (pick 1 1) (pick 1 :a) (pick :a :a))
        """));

    [Fact]
    public void TheSameSpecialisers_ReplaceTheMethod() => Assert.Equal("(new other)", Eval("""
        (defmethod collide ((x circle) (y rect)) 'new)
        (list (collide (circle 1) (rect 1 1)) (collide 1 1))
        """));

    [Fact]
    public void ARedefinedRecord_IsADifferentSpecialiser() => Assert.Equal("(old new)", Eval("""
        (defmethod kind ((x circle)) 'old)
        (define old (circle 2))
        (defrecord circle (radius))
        (defmethod kind ((x circle)) 'new)
        (list (kind old) (kind (circle 2)))
        """));

    [Fact]
    public void RecordTypesAreFoundInEnclosingScopes() => Assert.Equal("local", Eval("""
        (define (f)
          (defrecord local (a))
          (defmethod kind ((x local)) 'local)
          (kind (local 1)))
        (f)
        """));

    [Fact]
    public void ARecordTypeIsNotVisibleOutsideItsScope() => Fails(
        "defmethod: unknown type: local",
        "(define (f) (defrecord local (a)) 1) (f) (defmethod kind ((x local)) 1)");

    [Theory]
    [InlineData("(map area (list (circle 1) (rect 2 2)))", "(3 4)")]
    [InlineData("(defmethod kind ((x int)) (> x 1)) (filter kind '(1 2 3))", "(2 3)")]
    [InlineData("(define f area) (f (circle 1))", "3")]
    [InlineData("area", "#<generic area>")]
    [InlineData("(define other-name area) other-name", "#<generic area>")]
    [InlineData("(= area area)", "true")]
    [InlineData("(= area collide)", "false")]
    [InlineData("(= area circle)", "false")] // as when comparing two builtins
    [InlineData("(define old area) (defgeneric area (shape)) (list (= old area) (equals old area))", "(false false)")]
    [InlineData("(define a area) (defgeneric area (shape)) (a (circle 1))", "3")]
    public void GenericFunctionsAreValues(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void DefmethodAddsToTheGenericInScope() => Assert.Equal("(inner 3)", Eval("""
        (define (f)
          (defgeneric area (shape))
          (defmethod area ((s circle)) 'inner)
          (area (circle 1)))
        (list (f) (area (circle 1)))
        """));

    [Theory]
    [InlineData("(defgeneric count (n)) (defmethod count ((n int)) (if (= n 0) 'done (count (- n 1)))) (count 100000)")]
    // mutual recursion between a generic and a function
    [InlineData("""
        (defgeneric g (n))
        (define (f n) (if (= n 0) 'done (g (- n 1))))
        (defmethod g (n) (f n))
        (g 100000)
        """)]
    public void TailCallsThroughAGeneric_DoNotNest(string source) => Assert.Equal("done", Eval(source, maxDepth: 1));

    [Theory]
    [InlineData("(defgeneric f (n)) (defmethod f (n) (+ 1 (f n))) (f 1)")]
    [InlineData("(defgeneric f (n)) (defmethod f (n) (first (map f (list n)))) (f 1)")]
    public void UnboundedRecursion_IsReported(string source) => Fails("Call depth exceeded 100", source);

    [Fact]
    public void ADocStringSaysWhatAGenericFunctionDoes() =>
        Assert.Equal("\"(area shape)\\nThe area of shape.\"",
            Eval("(defgeneric area (shape) \"The area of shape.\") (doc-string 'area)"));

    [Theory]
    [InlineData("(area 1)", "area: no method for argument types (int)")]
    [InlineData("(kind (rect 1 2))", "kind: no method for argument types (rect)")]
    [InlineData("(defgeneric g (a b c)) (g nil \"\" g)", "g: no method for argument types (nil, string, function)")]
    [InlineData("(first (map area '(:a)))", "area: no method for argument types (keyword)")]
    [InlineData("(area)", "area takes 1 argument(s) but was given 0")]
    [InlineData("(collide 1)", "collide takes 2 argument(s) but was given 1")]
    [InlineData("(defmethod nothing (x) 1)", "defmethod: nothing is not a generic function; declare it with defgeneric")]
    [InlineData("(defmethod circle (x) 1)", "defmethod: circle is not a generic function; declare it with defgeneric")]
    [InlineData("(defmethod area (a b) 1)", "defmethod: area takes 1 parameter(s) but the method has 2")]
    [InlineData("(defmethod area ((s square)) 1)", "defmethod: unknown type: square")]
    [InlineData("(defmethod area ((s p:circle)) 1)", "defmethod: unknown type: p:circle")]
    [InlineData("(defmethod area)", "defmethod expects (defmethod name (parameter...) body...)")]
    [InlineData("(defmethod area (s))", "defmethod expects (defmethod name (parameter...) body...)")]
    [InlineData("(defmethod area s 1)", "defmethod expects (defmethod name (parameter...) body...)")]
    [InlineData("(defmethod 1 (s) 1)", "defmethod: expected the name of a generic function, got 1")]
    [InlineData("(defmethod area (1) 1)", "defmethod: expected a parameter name or (name type), got 1")]
    [InlineData("(defmethod area ((s)) 1)", "defmethod: expected a parameter name or (name type), got (s)")]
    [InlineData("(defmethod area ((s 1)) 1)", "defmethod: expected a parameter name or (name type), got (s 1)")]
    [InlineData("(defmethod collide (a a) 1)", "defmethod: duplicate parameter: a")]
    [InlineData("(defgeneric g)", "defgeneric expects (defgeneric name (parameter...) [\"doc\"])")]
    [InlineData("(defgeneric g (a) 1)", "defgeneric expects (defgeneric name (parameter...) [\"doc\"])")]
    [InlineData("(defgeneric 1 (a))", "defgeneric: expected a symbol to name the function, got 1")]
    [InlineData("(defgeneric g (1))", "defgeneric: parameters must be symbols, got 1")]
    [InlineData("(defgeneric g (a a))", "defgeneric: duplicate parameter: a")]
    [InlineData("(defrecord int (x))", "defrecord: int is the name of a built-in type")]
    [InlineData("(defrecord list ())", "defrecord: list is the name of a built-in type")]
    public void Rejects(string source, string message) => Fails(message, source);
}
