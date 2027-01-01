namespace Lispish.Tests;

public class MemberAssignmentTests
{
    private static string Run(string program)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(program).ToSyntax();
    }

    [Theory]
    [InlineData("(defclass C (method Take [this (n int)] Object (set! n \"x\") n)) (.Take (new C) 1)")]
    [InlineData("(defclass C (static Take [(n int)] Object (set! n nil) n)) (C:Take 1)")]
    [InlineData("(defclass C (property N Object) (constructor [this (n int)] (set! n \"x\") (set! (.N this) n))) (new C 1)")]
    [InlineData("(defrecord R [(a :type Int32)] (:members (method Take [this (n int)] Object (set! n \"x\") n))) (.Take (R 1) 1)")]
    [InlineData("(definterface I (Take [this (n int)] Object)) (def r (reify (:implements I (Take [this (n int)] (set! n \"x\") n)))) (.Take r 1)")]
    [InlineData("(defprotocol P (take [this (n :type Integer)])) (defrecord R []) (extend R P (take [this m] (set! m \"x\") m)) (take (R) 1)")]
    [InlineData("(defgeneric take [x]) (defmethod take [(n int)] (set! n \"x\") n) (take 1)")]
    [InlineData("(defgeneric take [x]) (defmethod take [(k keyword)] (set! k 5) k) (take :a)")]
    [InlineData("(defgeneric take [x]) (defmethod take [(b boolean)] (set! b \"x\") b) (take true)")]
    [InlineData("(defgeneric take [x]) (defmethod take [(l list)] (set! l [1]) l) (take (list 1))")]
    public void Set_holds_a_method_parameter_to_its_type(string program)
    {
        var error = Assert.Throws<EvalException>(() => Run(program));
        Assert.StartsWith("set!: ", error.Message);
    }

    [Theory]
    [InlineData("(defclass C (method Take [this (s string)] Object (set! s nil) s)) (.Take (new C) \"a\")", "nil")]
    [InlineData("(defclass C (method Take [this (n int)] int (set! n 5) n)) (.Take (new C) 1)", "5")]
    [InlineData("(defclass C (method Take [this (other C)] Object (set! other this) 1)) (.Take (new C) (new C))", "1")]
    [InlineData("(defgeneric rest-of [x]) (defmethod rest-of [(v vector)] (set! v (rest v)) (first v)) (rest-of [1 2])", "2")]
    [InlineData("(defgeneric more [x]) (defmethod more [(s lazy-seq)] (set! s (cons 0 s)) (count s)) (more (map inc [1]))", "2")]
    [InlineData("(defgeneric grow [x]) (defmethod grow [(n int)] (set! n (* n 1000000)) n) (grow 5000)", "5000000000")]
    [InlineData("(defprotocol P (take [this n])) (defrecord R []) (extend R P (take [this n] (set! n \"x\") n)) (take (R) 1)", "\"x\"")]
    public void Set_of_a_value_that_fits_a_method_parameter_is_kept(string program, string expected) =>
        Assert.Equal(expected, Run(program));
}
