namespace Lispish.Tests;

public class SizedIntegerTests
{
    private static string Run(string program) => new Evaluator().EvalAll(program).ToSyntax();

    [Theory]
    [InlineData("(type-of 30)", "Integer")]
    [InlineData("(def (p :type Int32) 30) (type-of p)", "Int32")]
    [InlineData("(def (p :type Int32) 1) (set! p 2) (type-of p)", "Int32")]
    [InlineData("(type-of (cast Int32 2))", "Int32")]
    [InlineData("(type-of (cast System.Int16 2))", "Int16")]
    [InlineData("(type-of (expect Int64 3))", "Int64")]
    [InlineData("(defn f [(c :type Int32)] (type-of c)) (f 5)", "Int32")]
    [InlineData("(defn f [] :returns Int16 7) (type-of (f))", "Int16")]
    [InlineData("(defrecord R [(x :type Int32)]) (type-of (:x (R 1)))", "Int32")]
    [InlineData("(def (p :type (or Int32 nil)) 1) (type-of p)", "Int32")]
    [InlineData("(def (p :type (or Int32 Integer)) 1) (type-of p)", "Integer")]
    [InlineData("(def (p :type Byte) 5) (type-of p)", "Byte")]
    [InlineData("(def (p :type System.UInt64) 5) (type-of p)", "Integer")]
    public void ADeclaredTypeOrACastGivesASize(string program, string expected) => Assert.Equal(expected, Run(program));

    [Theory]
    [InlineData("(type-of (+ (cast Int32 2) (cast Int32 3)))", "Int32")]
    [InlineData("(type-of (+ (cast Int32 2) 3))", "Integer")]
    [InlineData("(type-of (+ (cast Int16 2) (cast Int32 3)))", "Int32")]
    [InlineData("(type-of (+ (cast System.UInt32 2) (cast Int32 3)))", "Integer")]
    [InlineData("(type-of (+ (byte 2) (cast Int32 3)))", "Int32")]
    [InlineData("(type-of (+ (byte 5) (byte 5)))", "Byte")]
    [InlineData("(type-of (- (cast Int32 5)))", "Int32")]
    [InlineData("(- (byte 5))", "-5")]
    [InlineData("(type-of (/ (cast Int32 6) (cast Int32 2)))", "Int32")]
    [InlineData("(/ (cast Int32 3) (cast Int32 2))", "3/2")]
    [InlineData("(+ (cast Int32 2000000000) 2000000000)", "4000000000")]
    [InlineData("(reduce + 0 (list (byte 200) (byte 100)))", "300")]
    public void ArithmeticKeepsTheSizeOfTwoSizedIntegers(string program, string expected) =>
        Assert.Equal(expected, Run(program));

    [Theory]
    [InlineData("(+ (cast Int32 2000000000) (cast Int32 2000000000))")]
    [InlineData("(- (byte 1) (byte 2))")]
    [InlineData("(* (cast Int64 9223372036854775807) (cast Int64 2))")]
    [InlineData("(- (cast Int32 -2147483648))")]
    [InlineData("(/ (cast Int32 -2147483648) (cast Int32 -1))")]
    public void AResultThatDoesNotFitIsAnError(string program) =>
        Assert.Contains("does not fit", Assert.Throws<EvalException>(() => Run(program)).Message);

    [Theory]
    [InlineData("(type-of (as Int32 (cast Int32 2)))", "Int32")]
    [InlineData("(defn f [(x :type Integer)] (type-of x)) (f (cast Int32 1))", "Int32")]
    [InlineData("(defgeneric kind [x]) (defmethod kind [(x byte)] :byte) (defmethod kind [(x int)] :int) (def (p :type Byte) 5) (kind p)", ":byte")]
    public void ASizeGoesWithTheValue(string program, string expected) => Assert.Equal(expected, Run(program));

    [Fact]
    public void ASizedIntegerEqualsThePlainOne()
    {
        Assert.Equal("(true :a)", Run("(def (p :type Int32) 30) (list (= p 30) (get {30 :a} p))"));
        Assert.Equal("true", Run("(matches? Integer (cast Int32 1))"));
    }

    [Fact]
    public void StrictModeAcceptsSizedArithmetic() =>
        Assert.Equal("5", Run("(language :types :strict) (defn add [(a :type Int32) (b :type Int32)] :returns Int32 (+ a b)) (add 2 3)"));
}
