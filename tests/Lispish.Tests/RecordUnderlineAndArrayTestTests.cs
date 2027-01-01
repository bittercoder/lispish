namespace Lispish.Tests;

public class RecordUnderlineAndArrayTestTests
{
    [Fact]
    public void AWrongValueAtAKeyOfARecordFieldIsUnderlined()
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() =>
            own.EvalAll("(defrecord R [(a :type {:city String})])\n(R {:city 5})"));

        Assert.Contains("(line 2, column 11)", error.Message);
    }

    [Fact]
    public void ATestThatRefusesAnItemOfADotNetArrayRunsOnce()
    {
        using var own = new Evaluator();
        var runs = own.EvalAll("""
            (def seen (atom 0))
            (defn short? [text] (when (= text "bbb") (swap! seen inc)) (< (count text) 2))
            (defn f [(xs :type (Array (where String short? "short")))] xs)
            (try (f (System.Linq.Enumerable:ToArray ["a" "bbb"])) (catch System.Exception e nil))
            (deref seen)
            """).ToSyntax();

        Assert.Equal("1", runs);
    }
}
