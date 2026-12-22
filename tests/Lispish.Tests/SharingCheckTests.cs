using Lispish;

namespace Lispish.Tests;

/// <summary>spawn looks at its arguments and at what its function captured, and says if any of it is not immutable.</summary>
public class SharingCheckTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 1 };
    private readonly List<string> _warnings = [];

    public SharingCheckTests()
    {
        _evaluator.SharingWarning = _warnings.Add;
        _evaluator.ProcessCrashed = (_, _) => { };
    }

    public void Dispose() => _evaluator.StopProcesses();

    private string Run(string source)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = _evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Fact]
    public void ByDefaultAMutableArgumentIsWarnedOfAndTheProcessStarts()
    {
        Assert.StartsWith("#<pid", Run("(spawn (lambda (d) 1) (mutable-dict))"));
        var warning = Assert.Single(_warnings);
        Assert.Contains("spawn", warning);
        Assert.Contains("argument 1", warning);
    }

    [Fact]
    public void ImmutableArgumentsAreNotWarnedOf()
    {
        Run("(spawn (lambda (a b c d) 1) 1 \"s\" {:a #(1)} (atom 0))");
        Assert.Empty(_warnings);
    }

    [Fact]
    public void AMutableVariableTheFunctionUsesIsWarnedOf()
    {
        Run("(let (d (mutable-dict)) (spawn (lambda () (get d :a))))");
        var warning = Assert.Single(_warnings);
        Assert.Contains("spawn", warning);
        Assert.Contains("`d`", warning);
    }

    [Theory]
    [InlineData("spawn-link")]
    [InlineData("spawn-monitor")]
    public void TheOtherWaysToStartAProcessCheckTooAndSayWhichTheyAre(string start)
    {
        Run($"(spawn (async-lambda () (let (d (mutable-dict)) ({start} (lambda (x) 1) d))))");
        SpinWait.SpinUntil(() => _warnings.Count > 0, TimeSpan.FromSeconds(10));
        Assert.StartsWith($"{start}: argument 1", Assert.Single(_warnings));
    }

    [Fact]
    public void AMutableVariableUsedInsideALiteralIsWarnedOf()
    {
        Run("(let (d (mutable-dict)) (spawn (lambda () {:k #(d)})))");
        Assert.Contains("`d`", Assert.Single(_warnings));
    }

    [Fact]
    public void AMutableVariableTheFunctionDoesNotUseIsNotWarnedOf()
    {
        Run("(let (d (mutable-dict)) (spawn (lambda () 1)))");
        Assert.Empty(_warnings);
    }

    [Fact]
    public void ImmutableVariablesAreNotWarnedOf()
    {
        Run("(let (n 1 a (atom 0) m {:k 1}) (spawn (lambda () (list n a m))))");
        Assert.Empty(_warnings);
    }

    [Fact]
    public void StrictMakesItAnErrorAndNoProcessStarts()
    {
        _evaluator.SharingCheck = SharingCheck.Strict;
        var error = Assert.Throws<EvalException>(() => Run("(spawn (lambda (d) 1) (mutable-dict))"));
        Assert.Contains("argument 1", error.Message);
        Assert.Throws<EvalException>(() => Run("(let (d (mutable-dict)) (spawn (lambda () (get d :a))))"));
        Assert.Empty(_warnings);
    }

    [Fact]
    public void OffSaysNothing()
    {
        _evaluator.SharingCheck = SharingCheck.Off;
        Run("(spawn (lambda (d) 1) (mutable-dict))");
        Assert.Empty(_warnings);
    }

    [Theory]
    [InlineData("(sharing-check)", ":warn")]
    [InlineData("(sharing-check :strict)", ":strict")]
    [InlineData("(do (sharing-check :off) (sharing-check))", ":off")]
    public void AProgramReadsAndSetsTheCheck(string source, string expected) => Assert.Equal(expected, Run(source));

    [Fact]
    public void AProgramCanMakeItStrict()
    {
        Run("(sharing-check :strict)");
        Assert.Throws<EvalException>(() => Run("(spawn (lambda (d) 1) (mutable-dict))"));
    }

    [Fact]
    public void AnUnknownSettingIsAnError() => Assert.Throws<EvalException>(() => Run("(sharing-check :loud)"));
}
