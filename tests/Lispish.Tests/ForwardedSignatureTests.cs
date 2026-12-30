using Lispish;

namespace Lispish.Tests;

public class ForwardedSignatureTests
{
    private const string Server =
        "(defserver counter\n  (init [start] start)\n  (call [:get state] (reply state state)))\n";

    private static SignatureLine Signature(string source)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        return new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor)!;
    }

    [Theory]
    [InlineData("(spawn supervisor :one-for-one |", "(spawn supervisor strategy children [:max-restarts 3] [:per 5000])", 2)]
    [InlineData("(spawn-link supervisor |", "(spawn-link supervisor strategy children [:max-restarts 3] [:per 5000])", 1)]
    [InlineData("(spawn supervisor :one-for-one (list) :per 5 |", "(spawn supervisor strategy children [:max-restarts 3] [:per 5000])", 3)]
    [InlineData("(child :c supervisor |", "(child id supervisor strategy children [:max-restarts 3] [:per 5000])", 2)]
    [InlineData("(defn worker [a b] a)\n(spawn-monitor worker 1 |", "(spawn-monitor worker a b)", 2)]
    [InlineData(Server + "(spawn counter |", "(spawn counter start)", 1)]
    public void TheParametersOfTheFunctionThatIsPassedOnToAreShown(string source, string label, int active)
    {
        var line = Signature(source);

        Assert.Equal(label, line.Label);
        Assert.Equal(active, line.Active);
    }

    [Fact]
    public void TheLineIsAboutTheFunctionThatIsPassedOnTo() =>
        Assert.Equal("supervisor", Signature("(spawn supervisor |").Name);

    [Theory]
    [InlineData("(spawn |", "(spawn f & args)")]
    [InlineData("(spawn supervisor|", "(spawn f & args)")]
    [InlineData("(spawn unknown |", "(spawn f & args)")]
    [InlineData("(let [w inc] (spawn w |", "(spawn f & args)")]
    [InlineData("(defn spawn [a b] a)\n(spawn inc |", "(spawn a b)")]
    public void OtherwiseTheCallIsShownAsItIsWritten(string source, string label) =>
        Assert.Equal(label, Signature(source).Label);
}
