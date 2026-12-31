namespace Lispish.Tests;

public class GenericDeclarationTests
{
    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Message;

    [Fact]
    public void A_function_declares_type_variables_after_its_name()
    {
        Assert.Equal("2", Run("(defn pick<A> [(x :type A) (y :type A)] :returns A y) (pick 1 2)"));
        Assert.Equal("(1 2)", Run("(defn all<A> [(xs :type (List A))] :returns (List A) xs) (all (list 1 2))"));
        Assert.Contains("xs must be a list", Fails("(defn all<A> [(xs :type (List A))] xs) (all 1)"));
    }

    [Fact]
    public void A_where_type_rule_holds_a_variable_to_a_net_type()
    {
        const string Max = """
            (defn larger<A> [(a :type A) (b :type A)]
              (declare (where-type A System.IComparable<A>))
              (if (> a b) a b))
            """;
        Assert.Equal("2", Run(Max + "(larger 1 2)"));
        Assert.Contains("a must be System.IComparable", Fails(Max + "(larger (atom 1) 2)"));
        Assert.Contains("no type variable B", Fails("(defn f<A> [(a :type A)] (declare (where-type B System.IComparable<B>)) a)"));
    }

    [Fact]
    public void Deftype_takes_variables_and_is_applied_to_types()
    {
        const string Pair = "(deftype Pair<A,B> (Tuple A B)) ";
        Assert.Equal("[1 \"a\"]", Run(Pair + "(defn f [(p :type (Pair Integer String))] p) (f [1 \"a\"])"));
        Assert.Contains("p", Fails(Pair + "(defn f [(p :type (Pair Integer String))] p) (f [\"a\" 1])"));
        Assert.Equal("[1 2]", Run(Pair + "(defn f [(p :type Pair)] p) (f [1 2])"));
        Assert.Contains("Pair takes 2 types, got 1", Fails(Pair + "(defn f [(p :type (Pair Integer))] p)"));
    }

    [Fact]
    public void Unions_of_a_name_keep_their_own_variables()
    {
        const string Code = """
            (require lispish.results :as results)
            (defunion Result (Good x))
            (defn f [(x :type (results/Result Integer))] x)
            (defn g [(x :type Result)] x)
            (g (Good 1))
            (f (results/Ok 2))
            """;
        Assert.Contains("Ok", Run(Code));
        Assert.Contains("unknown type operator", Fails("(defn f [(x :type (Boolean Integer))] x)"));
    }

    [Fact]
    public void Option_and_Result_are_unions_that_a_program_requires()
    {
        const string Require = "(require lispish.results :as results :refer (Some None Ok Failure Some? None? Ok? Failure? Result?)) ";
        Assert.Equal("5", Run(Require + "(defn f [(r :type (results/Result Integer))] (match r (Ok v) v (Failure why) 0)) (f (Ok 5))"));
        Assert.Equal("0", Run(Require + "(defn f [(o :type (results/Option String))] (match o (Some v) 1 (None) 0)) (f (None))"));
        Assert.Contains("o must be", Fails(Require + "(defn f [(o :type (results/Option String))] o) (f 1)"));
    }
}
