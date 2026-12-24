using Lispish;

namespace Lispish.Tests;

public class RecordTests
{
    private const string Definitions = """
        (defrecord circle (radius))
        (defrecord rect (width height))
        (defrecord unit ())
        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Definitions + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static EvalException Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
        return error;
    }

    [Theory]
    [InlineData("(defrecord point (x y))", "point")] // returns the type name
    [InlineData("(circle-radius (circle 2))", "2")]
    [InlineData("(rect-height (rect 2 3))", "3")]
    [InlineData("(circle? (circle 2))", "true")]
    [InlineData("(circle? (rect 1 2))", "false")]
    [InlineData("(circle? 2)", "false")]
    [InlineData("(circle? nil)", "false")]
    [InlineData("(circle 2)", "#<circle :radius 2>")]
    [InlineData("(rect \"a\" '(1))", "#<rect :width \"a\" :height (1)>")]
    [InlineData("(unit)", "#<unit>")]
    [InlineData("(unit? (unit))", "true")]
    [InlineData("(list (circle (circle 1)))", "(#<circle :radius #<circle :radius 1>>)")]
    [InlineData("(map circle-radius (map circle '(1 2)))", "(1 2)")] // they are functions like any other
    [InlineData("(if (unit) 'yes 'no)", "yes")]
    public void Records(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void NamesAreBoundInTheCurrentScope()
    {
        Assert.Equal("1", Eval("(define (f) (defrecord local (a)) (local-a (local 1))) (f)"));
        Fails("Unbound symbol: local", "(define (f) (defrecord local (a)) 1) (f) (local 1)");
    }

    [Theory]
    [InlineData("(= (circle 2) (circle 2))", "true")]
    [InlineData("(= (circle 2) (circle 3))", "false")]
    [InlineData("(= (circle 2) (circle 2.0))", "false")] // fields must be of the same type
    [InlineData("(= (unit) (unit))", "true")]
    [InlineData("(= (circle 2) nil)", "false")]
    [InlineData("(/= (circle 2) (circle 3))", "true")]
    [InlineData("(= (circle (lazy-seq '(1))) (circle '(1)))", "true")]
    [InlineData("(= (list (circle 2)) (list (circle 2)))", "true")]
    [InlineData("(equals (circle 2) (circle 2))", "true")]
    [InlineData("(equals (circle 2) (circle 3))", "false")]
    [InlineData("(equals (circle 2) (rect 2 2))", "false")]
    [InlineData("(equals (circle 2) 2)", "false")]
    [InlineData("(equals (list (circle 2)) (list (rect 2 2)))", "false")]
    public void Equality(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(= (circle 2) (rect 1 2))", "=: cannot compare #<circle :radius 2> with #<rect :width 1 :height 2>")]
    [InlineData("(= (circle 2) 2)", "=: cannot compare #<circle :radius 2> with 2")]
    [InlineData("(< (circle 2) (circle 3))", "<: cannot compare #<circle :radius 2> with #<circle :radius 3>")]
    // a redefinition is a new type, even with the same fields
    [InlineData("(define old (unit)) (defrecord unit ()) (= old (unit))", "=: cannot compare #<unit> with #<unit>")]
    public void ComparingDifferentKinds_IsAnError(string source, string message) => Fails(message, source);

    [Fact]
    public void OldInstancesKeepTheOldType() => Assert.Equal("(false false 1)", Eval("""
        (define old (circle 1))
        (define old-radius circle-radius)
        (defrecord circle (radius))
        (list (circle? old) (equals old (circle 1)) (old-radius old))
        """));

    [Fact]
    public void EqualRecords_HaveEqualHashCodes()
    {
        using var evaluator = new Evaluator();
        foreach (var e in Parser.ParseAll(Definitions)) evaluator.Eval(e);
        var lazy = evaluator.Eval(Parser.Parse("(circle (lazy-seq '(1)))"));
        var plain = evaluator.Eval(Parser.Parse("(circle '(1))"));

        Assert.True(lazy.Equals(plain));
        Assert.Equal(lazy.GetHashCode(), plain.GetHashCode());
    }

    [Theory]
    [InlineData("(circle)", "circle takes 1 argument(s) but was given 0")]
    [InlineData("(rect 1 2 3)", "rect takes 2 argument(s) but was given 3")]
    [InlineData("(circle-radius)", "circle-radius takes exactly one argument")]
    [InlineData("(circle-radius 2)", "circle-radius: expected a circle, got 2")]
    [InlineData("(circle-radius (unit))", "circle-radius: expected a circle, got #<unit>")]
    [InlineData("(circle? 1 2)", "circle? takes exactly one argument")]
    [InlineData("(defrecord)", "defrecord expects (defrecord name (field...))")]
    [InlineData("(defrecord a b)", "defrecord expects (defrecord name (field...))")]
    [InlineData("(defrecord a (b) c)", "defrecord expects (defrecord name (field...))")]
    [InlineData("(defrecord 1 (b))", "defrecord: expected a symbol to name the record, got 1")]
    [InlineData("(defrecord p:a (b))", "defrecord: expected a symbol to name the record, got p:a")]
    [InlineData("(defrecord a (1))", "defrecord: field names must be symbols, got 1")]
    [InlineData("(defrecord a (b b))", "defrecord: duplicate field: b")]
    public void Rejects(string source, string message) => Fails(message, source);

    [Theory]
    [InlineData("(chain 100000 (unit))", "A record is nested too deeply to print")]
    [InlineData("(equals (chain 100000 (unit)) (chain 100000 (unit)))", "Records are nested too deeply to compare")]
    public void VeryDeepRecords_AreReportedNotCrashed(string expression, string message) => SmallStack.Run(() =>
    {
        var error = Assert.Throws<EvalException>(() => Eval(
            "(define (chain n r) (if (= n 0) r (chain (- n 1) (circle r))))" + expression));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    });
}
