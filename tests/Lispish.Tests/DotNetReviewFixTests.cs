using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public interface INamed
{
    string Name { get; set; }
    string this[int index] { get; set; }
}

/// <summary>Implements its interface explicitly, so only a cast reaches the members.</summary>
public class ExplicitlyNamed : INamed
{
    private string _name = "first";
    private string _item = "none";
    string INamed.Name { get => _name; set => _name = value; }
    string INamed.this[int index] { get => _item; set => _item = value; }
}

public abstract class AbstractError : Exception
{
    protected AbstractError(string message) : base(message) { }
    protected AbstractError(string message, Exception inner) : base(message, inner) { }
    public abstract int Code { get; }
}

public abstract class PlainAbstractError : Exception
{
    protected PlainAbstractError(string message) : base(message) { }
    protected PlainAbstractError(string message, Exception inner) : base(message, inner) { }
}

public static class TwoSelectors
{
    public static int Which(Func<long, int> selector) => selector(1);
    public static long Which(Func<long, long> selector) => selector(1);
}

/// <summary>A partial order, in which two different values with the same weight can't be ordered.</summary>
public class Partial(int weight, string name)
{
    private readonly int _weight = weight;
    private readonly string _name = name;
    private bool Same(Partial other) => _weight == other._weight && _name == other._name;
    public static bool operator <(Partial a, Partial b) => a._weight < b._weight;
    public static bool operator >(Partial a, Partial b) => a._weight > b._weight;
    public static bool operator <=(Partial a, Partial b) => a < b || a.Same(b);
    public static bool operator >=(Partial a, Partial b) => a > b || a.Same(b);
}

public class DotNetReviewFixTests
{
    // ---- delegates made while a sequence is read, after Eval has returned

    private const string Count = "(fn [xs] (System.Linq.Enumerable:Count xs (fn [x] (> x 1))))";

    [Theory]
    [InlineData("(map " + Count + " (list (list 1 2 3)))", "(2)")]
    [InlineData("(lazy-seq (list (" + Count + " (list 1 2 3))))", "(2)")]
    [InlineData("(filter " + Count + " (list (list 1 2 3)))", "((1 2 3))")]
    [InlineData("(defrecord box [n]) (defmethod empty? [(b box)] (= (box-n b) 0)) "
        + "(defmethod first [(b box)] (" + Count + " (list 1 2 3))) "
        + "(defmethod rest [(b box)] (box (- (box-n b) 1))) (box 1)", "(2)")]
    public void MakesDelegatesWhileASequenceIsRead(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    // ---- errors that must not escape as raw .NET exceptions

    [Fact]
    public void ReportsAFailureToDispose() => Fails("using: disposing w failed: Cannot access a closed Stream.",
        "(def s (new System.IO.MemoryStream)) "
        + "(using [w (new System.IO.StreamWriter s)] (.Write w \"x\") (.Close s))");

    [Fact]
    public void CatchesAFailureToDispose() => Assert.Equal(":caught", Eval(
        "(def s (new System.IO.MemoryStream)) (try (using [w (new System.IO.StreamWriter s)] "
        + "(.Write w \"x\") (.Close s)) (catch System.ObjectDisposedException e :caught))"));

    [Theory]
    [InlineData("(new System.Collections.Generic.SortedSet<System.Object> (list 1 \"a\"))")]
    [InlineData("(def h (new System.Collections.Generic.List<System.Collections.Generic.SortedSet<System.Object>>)) "
        + "(.Add h (list 1 \"a\"))")]
    public void ReportsACollectionThatCannotBeMade(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Contains("Failed to compare", error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    // ---- a one-pass .NET sequence is walked once

    private const string Queue = "(def q (new System.Collections.Concurrent.BlockingCollection<System.Int32>)) "
        + "(.Add q 1) (.Add q 2) (.Add q 3) (.Add q 4) (.CompleteAdding q) "
        + "(def items (.GetConsumingEnumerable q)) ";

    [Theory]
    [InlineData("(def seen (new System.Collections.Generic.List<System.Int32>)) "
        + "(doseq [x items] (.Add seen x)) (map identity seen)", "(1 2 3 4)")]
    [InlineData("(some identity items)", "1")]
    [InlineData("(every? (fn [x] (/= x 2)) items)", "false")]
    [InlineData("(last items)", "4")]
    public void WalksAOnePassSequenceOnce(string walk, string expected) =>
        Assert.Equal(expected, Eval(Queue + walk));

    // ---- set! through a cast

    private const string Named = "(def x (new Lispish.Tests.ExplicitlyNamed)) ";

    [Theory]
    [InlineData("(set! (.Name (cast Lispish.Tests.INamed x)) \"n\") (.Name (cast Lispish.Tests.INamed x))", "\"n\"")]
    [InlineData("(set! (.Item (cast Lispish.Tests.INamed x) 0) \"i\") (.Item (cast Lispish.Tests.INamed x) 0)",
        "\"i\"")]
    public void SetsThroughACast(string source, string expected) => Assert.Equal(expected, Eval(Named + source));

    // ---- exceptions that wrap a function's own

    private const string Fail = "(cast System.Action (fn [] (throw (new System.TimeoutException \"t\"))))";

    [Theory]
    [InlineData("(try (System.Threading.Tasks.Parallel:Invoke " + Fail + ") "
        + "(catch System.AggregateException e (.Message (.InnerException e))))", "\"t\"")]
    [InlineData("(try (System.Threading.Tasks.Parallel:Invoke " + Fail + " " + Fail + ") "
        + "(catch System.AggregateException e (.Count (.InnerExceptions e))))", "2")]
    [InlineData("(try (.Wait (System.Threading.Tasks.Task:Run " + Fail + ")) "
        + "(catch System.AggregateException e (.Name (.GetType (.InnerException e)))))", "\"TimeoutException\"")]
    public void KeepsAnAggregateOfAFunctionsErrors(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    // ---- defexception with an abstract base

    [Fact]
    public void RefusesABaseWithAbstractMembers() => Fails(
        "defexception: Lispish.Tests.AbstractError has abstract members",
        "(defexception E :base Lispish.Tests.AbstractError [])");

    [Fact]
    public void AllowsAnAbstractBaseWithNothingToImplement() => Assert.Equal("\"m\"", Eval(
        "(defexception E :base Lispish.Tests.PlainAbstractError []) (.Message (new E \"m\"))"));

    // ---- a lambda whose delegate could be one of several

    [Fact]
    public void SuggestsACastWhenAFunctionMakesACallAmbiguous()
    {
        var error = Assert.Throws<EvalException>(() => Eval("(Lispish.Tests.TwoSelectors:Which (fn [x] x))"));
        Assert.EndsWith("; say which delegate a function is with (cast System.Func<...> function)", error.Detail);
    }

    [Fact]
    public void CallsTheOverloadTheCastNames() => Assert.Equal("3", Eval(
        "(System.Linq.Enumerable:Sum (list 1 2) (cast System.Func<System.Int64,System.Int64> (fn [x] x)))"));

    // ---- operators of a partial order

    private const string Pair = "(def a (new Lispish.Tests.Partial 1 \"a\")) "
        + "(def b (new Lispish.Tests.Partial 1 \"b\")) ";

    [Theory]
    [InlineData("(list (< a b) (> a b) (<= a b) (>= a b))", "(false false false false)")]
    [InlineData("(list (<= a a) (>= a a) (< a a))", "(true true false)")]
    public void UsesTheOperatorWritten(string source, string expected) => Assert.Equal(expected, Eval(Pair + source));
}
