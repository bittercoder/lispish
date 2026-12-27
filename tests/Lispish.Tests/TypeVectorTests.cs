namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class TypeVectorTests
{
    private static string Eval(string text)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(text).ToSyntax();
    }

    [Theory]
    [InlineData("(defrecord point [x y]) (point-y (point 1 2))", "2")]
    [InlineData("(defexception Bad [(Code int) Name]) (.Code (new Bad \"m\" 3 \"n\"))", "3")]
    [InlineData("(defexception Worse :base System.ArgumentException [Code]) (.Code (new Worse \"m\" 3))", "3")]
    [InlineData("(defgeneric area [shape]) (defmethod area [(shape int)] shape) (area 4)", "4")]
    [InlineData("(defprotocol Show (show [x])) (extend int Show (show [x] x)) (show 5)", "5")]
    [InlineData("(defrecord r [a]) (defprotocol Get (got [x])) (extend r Get (got [this] (r-a this))) (got (r 6))", "6")]
    [InlineData("(defunion u (one a) (none)) (match (one 1) (one x) x (none) 0)", "1")]
#if NET11_0_OR_GREATER
    [InlineData("(defunion u (:members (method Twice [this] int 2)) System.String System.Uri) (.Twice (new u \"a\"))", "2")]
#endif
    [InlineData("(defclass Adder (method Add [this (a int) (b int)] int (+ a b))) (.Add (new Adder) 1 2)", "3")]
    [InlineData("(defclass Holder (field F int) (constructor [this (n int)] (set! (.F this) n))) (.F (new Holder 7))", "7")]
    [InlineData("(defclass S (static Two [] int 2)) (S:Two)", "2")]
    [InlineData("(defclass P (property V int (get [this] 8))) (.V (new P))", "8")]
    [InlineData("(definterface IOne (One [this] int)) (.One (reify (:implements IOne (One [this] 1))))", "1")]
    [InlineData("(.ToString (reify (:extends System.Object (ToString [this] \"x\"))))", "\"x\"")]
    public void TypesTakeVectors(string code, string result) => Assert.Equal(result, Eval(code));
}
