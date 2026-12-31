namespace Lispish.Tests;

/// <summary>A very deeply nested value is checked without needing the thread's stack.</summary>
public class DeepValueCheckTests
{
    [Theory]
    [InlineData("{:next (Chain A)}", "{:next c}")]
    [InlineData("(and {:next (Chain A)} {:n Integer})", "{:next c :n 1}")]
    [InlineData("(or {:next (Chain A)} {:other (Chain A)})", "{:next c}")]
    [InlineData("(or {:next (Chain A) :extra Integer} {:next (Chain A)})", "{:next c}")]
    [InlineData("(or (List (Chain A)) (Vector (Chain A)))", "[c]")]
    public void AValueNestedThroughWhatHoldsItIsCheckedToTheBottom(string field, string holding)
    {
        Exception? failed = null;
        // A small stack, so that a check that takes a frame for each level runs out of it.
        var thread = new Thread(() => failed = Record.Exception(() =>
        {
            using var evaluator = new Evaluator();
            evaluator.EvalAll($"(defunion Chain<A> (end (v :type A)) (link (rest :type {field})))"
                + $"(defn build [leaf] (loop [i 0 c (end leaf)] (if (< i 5000) (recur (inc i) (link {holding})) c)))"
                + "(defn take [(c :type (Chain Integer))] :ok)");

            Assert.Equal(":ok", evaluator.EvalAll("(take (build 1))").ToSyntax());
            Assert.Throws<EvalException>(() => evaluator.EvalAll("(take (build \"one\"))"));
        }), 256 * 1024);
        thread.Start();
        thread.Join();

        Assert.Null(failed);
    }
}
