namespace Lispish.Tests;

public class TypeTestRunsOnceTests
{
    private const string Even =
        "(def runs (atom 0))\n(defconstraint even-number :on Integer [] :check (fn [n] (swap! runs inc) (= 0 (mod n 2))) :error (fn [v & more] \"is refused\"))\n";

    [Theory]
    [InlineData("(defn f [(n :type (Integer :even-number))] n)\n(try (f 3) (catch System.Exception e nil))")]
    [InlineData("(defn f [(n :type (where Integer (fn [n] (swap! runs inc) false) \"never\"))] n)\n(try (f 3) (catch System.Exception e nil))")]
    [InlineData("(defrecord r [(n :type (Integer :even-number))])\n(try (r 3) (catch System.Exception e nil))")]
    public void A_test_that_refuses_a_value_runs_once(string call)
    {
        using var own = new Evaluator();
        Assert.Equal("1", own.EvalAll($"{Even}{call}\n@runs").ToSyntax());
    }
}
