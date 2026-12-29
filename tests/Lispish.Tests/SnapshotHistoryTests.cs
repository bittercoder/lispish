using Lispish;

namespace Lispish.Tests;

// Any snapshot transaction in the process keeps old values, so these can't run beside one.
/// <summary>A tref keeps its old values only while a snapshot transaction may read them.</summary>
[TestClass(DisableParallelization = true)]
public class SnapshotHistoryTests
{
    private static TRefCell Cell(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.IsType<TRefCell>(evaluator.EvalAll(source));
    }

    // A snapshot that fails or waits stops keeping the values it replaced.
    [Theory]
    [InlineData("(try (dosync :isolation :snapshot (throw (new System.Exception \"no\"))) (catch System.Exception e nil))")]
    [InlineData("(def w (tref 0)) (def t (dosync-async :isolation :snapshot (when (= @w 0) (retry)) @w))")]
    public void NothingKeepsOldValuesOnceNoSnapshotIsRunning(string before)
    {
        Assert.Null(Cell(before + " (def a (tref 0)) (dosync (swap! a inc)) a").State.Older);
    }

    [Fact]
    public void ATrefDropsItsOldValuesWhenTheLastSnapshotEnds() =>
        Assert.Null(Cell(TransactionTests.Overtaken + "(dosync :isolation :snapshot (overtake) @a) a").State.Older);
}
