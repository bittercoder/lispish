namespace Lispish.Tests;

public class TypedParameterTests
{
    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData("(defn f [(x :type String)] x) (f \"a\")", "\"a\"")]
    [InlineData("(defn f [(x :type (or String nil))] x) (f nil)", "nil")]
    [InlineData("((fn [(x :type Integer)] x) 1)", "1")]
    [InlineData("(defn f [&optional (n :type Integer)] n) (f)", "nil")]
    [InlineData("(defn f [&optional (n 2 \"how many\" :type Integer)] n) (f)", "2")]
    [InlineData("(defn f [&key (sep nil \"what parts\" :type String)] sep) (f :sep nil)", "nil")]
    [InlineData("(defn f [(x :type Int64) & (more :type Number)] more) (f 1 2.5 3)", "(2.5 3)")]
    [InlineData("(defn f [({:keys [a]} :type Map)] a) (f {:a 1})", "1")]
    [InlineData("(defn f [(x :type (List (or Integer nil)))] x) (f (list 1 nil))", "(1 nil)")]
    [InlineData("(defn f [(x :type (String :min-length 2 :matches \"^a\"))] x) (f \"ab\")", "\"ab\"")]
    [InlineData("(defn f [(x :type lispish/List)] x) (f (list))", "()")]
    [InlineData("(defn f [(x :type System.Uri)] x) (str (f (new System.Uri \"http://a/\")))", "\"http://a/\"")]
    [InlineData("(import System.Text.StringBuilder) (defn f [(x :type StringBuilder)] 1) (f (new StringBuilder))", "1")]
    [InlineData("(defrecord P [x]) (defn f [(p :type P)] p) (P? (f (P 1)))", "true")]
    [InlineData("(defunion S (C r) (R w)) (defn f [(s :type S)] 1) (f (R 2))", "1")]
    [InlineData("(def (port :type Int32) 8080) port", "8080")]
    [InlineData("(defmacro m [(x :type Symbol)] `(quote ~x)) (m abc)", "abc")]
    [InlineData("(defn-async f [(x :type Integer)] x) (await (f 1))", "1")]
    [InlineData("(defgeneric d [x]) (defmethod d [(x Integer)] 1) (defmethod d [(x Number)] 2) (list (d 1) (d 1.5))", "(1 2)")]
    [InlineData("(defclass Foo (method Bar [this (x Int32)] Integer x)) (.Bar (new Foo) 3)", "3")]
    [InlineData("(defn f [(a :type Atom) (p :type Pid) (t :type TRef)] 1) (f (atom 1) (spawn (fn [] 1)) (tref 1))", "1")]
    [InlineData("(defn f [n & (xs :type Integer)] (if (> n 0) (recur (- n 1) xs) xs)) (f 1 2 3)", "(2 3)")]
    [InlineData("(defunion S (C r) (R w)) (defn f [&key (s nil :type S)] s) (f :s nil)", "nil")]
    [InlineData("(defunion Id (user-id v)) (defn f [(i :type Id)] 1) (f (user-id 2))", "1")]
    [InlineData("(defn f [&key (kind :type)] kind) (f)", ":type")]
    [InlineData("(defgeneric d [x]) (defmethod d [(x Any)] 1) (d nil)", "1")]
    [InlineData("(defn f [&key (mode :type \"what to do\")] mode) (f)", ":type")]
    public void A_value_that_fits_is_taken(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn f [(x :type String)] x) (f 1)", "f: x must be String, but was given 1, an Integer")]
    [InlineData("(defn f [(x :type Int32)] x) (f 3000000000)", "f: x must be Int32, but was given 3000000000, an Integer")]
    [InlineData("(defn f [(x :type Boolean)] x) (f 1)", "f: x must be Boolean, but was given 1, an Integer")]
    [InlineData("(defn f [(n :type Int32)] (if (< n 3) (recur \"a\") n)) (f 0)", "f: n must be Int32, but was given \"a\", a String")]
    [InlineData("(defrecord P [x]) (defrecord Q [x]) (defn f [(p :type P)] p) (f (Q 1))", "f: p must be P, but was given #<Q :x 1>, a Q")]
    [InlineData("(defn f [&optional (n \"a\" :type Integer)] n)", "f: the default of n must be Integer, but is \"a\", a String")]
    [InlineData("(def x (list)) (defn f [&key (n x :type Integer)] n) (f)", "f: the default of n must be Integer, but is (), a List")]
    [InlineData("(def (port :type Int32) \"1\")", "def: port must be Int32, but was given \"1\", a String")]
    [InlineData("(defn f [(n :type (or (where Integer (fn [x] false) \"an even number\") String))] n) (f true)", "f: n must be (or (where Integer (fn [x] false) \"an even number\") String), but was given true, a Boolean")]
    public void A_value_that_does_not_fit_fails_on_entry(string code, string message) => Assert.Equal(message, Fails(code));

    [Theory]
    [InlineData("(Integer :max limit)", ":max takes a number, but was given limit")]
    [InlineData("(Number :min \"1\")", ":min takes a number, but was given \"1\"")]
    [InlineData("(String :min-length n)", ":min-length takes a whole number of 0 or more, but was given n")]
    [InlineData("(String :max-length -1)", ":max-length takes a whole number of 0 or more, but was given -1")]
    [InlineData("(String :matches 1)", ":matches takes a pattern in a string, but was given 1")]
    [InlineData("(String :matches \"(\")", ":matches cannot read the pattern \"(\"")]
    [InlineData("(String :max 3)", ":max bounds a number, and String is not one")]
    [InlineData("(List String :min 1)", ":min bounds a number, and List is not one")]
    [InlineData("(Integer :min-length 2)", ":min-length bounds a length, and Integer has none")]
    [InlineData("(Map Keyword String :max-length 1)", ":max-length bounds a length, and Map has none")]
    [InlineData("(List String :matches \"a\")", ":matches is a pattern for a string, and List is not one")]
    [InlineData("(Number :matches \"a\")", ":matches is a pattern for a string, and Number is not one")]
    public void A_bound_that_cannot_be_applied_is_refused(string type, string message) =>
        Assert.Equal(message, Fails($"(defn f [(x :type {type})] x)"));

    [Fact]
    public void Going_round_again_does_not_change_what_a_function_hashes_to()
    {
        using var evaluator = new Evaluator();
        var function = evaluator.EvalAll(
            "(defn f [n & (xs :type Integer)] (if (> n 0) (recur (- n 1) xs) xs)) f");
        var before = function.GetHashCode();

        evaluator.EvalAll("(f 1 2)");

        Assert.Equal(before, function.GetHashCode());
    }

    [Theory]
    [InlineData("(defn f [(x :type String) &key (n 1 \"how many\" :type Integer)] x) (signature f)", "(f (x :type String) &key (n 1 :type Integer))")]
    [InlineData("(defn f [& (xs :type String)] xs)", "(f & (xs :type String))")]
    public void The_signature_shows_each_type(string code, string expected)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(code);

        Assert.Equal(expected, evaluator.SignaturesOf("f")[0].ToString());
    }

    [Fact]
    public void The_parameters_of_a_signature_carry_their_types()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn f [(x :type (or String nil)) &key (n 1 :type Integer)] x)");

        var parameters = evaluator.SignaturesOf("f")[0].Parameters;

        Assert.Equal(["x", "n"], parameters.Select(p => p.Name));
        Assert.Equal(["(or String nil)", "Integer"], parameters.Select(p => p.Type?.ToString()));
        Assert.Equal("1", parameters[1].Default);
    }

    [Theory]
    [InlineData("(type-of 1)", "Integer")]
    [InlineData("(type-of \"a\")", "String")]
    [InlineData("(type-of nil)", "nil")]
    [InlineData("(type-of +)", "Function")]
    [InlineData("(defrecord P [x]) (type-of (P 1))", "P")]
    [InlineData("(defrecord P [x]) (map dotnet-type-name (types :record))", "(P)")]
    [InlineData("(defunion S (C r) (R w)) (map dotnet-type-name (types :union))", "(S)")]
    [InlineData("(map dotnet-type-name (types :match \"Integer\"))", "(BigInteger Integer)")]
    public void Types_can_be_asked_for(string code, string expected) => Assert.Equal(expected, Run(code));
}
