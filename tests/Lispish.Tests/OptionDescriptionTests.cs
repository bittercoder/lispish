namespace Lispish.Tests;

public class OptionDescriptionTests
{
    private const string Connect =
        "(defn connect \"Connects.\" [host &key (port 80 \"the port to use\") (secure nil \"whether to use TLS\")] (list host port secure))\n";

    private const string Doc = "Connects.\n\n:port - the port to use\n\n:secure - whether to use TLS";

    [Fact]
    public void ADescribedOptionKeepsItsDefault()
    {
        using var evaluator = new Evaluator();

        Assert.Equal("(\"a\" 80 nil)", evaluator.EvalAll(Connect + "(connect \"a\")").ToSyntax());
    }

    [Theory]
    [InlineData(Connect)]
    [InlineData("(defn connect [host &key (port 80 \"the port to use\") (secure nil \"whether to use TLS\")] \"Connects.\" host)\n")]
    public void TheDocListsTheDescriptions(string definition)
    {
        using var evaluator = new Evaluator();
        var unrun = new Completer(evaluator).Help("connect", definition)!.Doc;

        evaluator.EvalAll(definition);

        Assert.Equal(Doc, unrun);
        Assert.Equal(Doc, new Completer(evaluator).Help("connect")!.Doc);
    }

    [Theory]
    [InlineData("")]
    [InlineData(Connect)]
    public void ASignatureLeavesTheDescriptionsOut(string before)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(before);
        var text = (before.Length == 0 ? Connect : "") + "(connect ";

        var line = new SignatureHelper(evaluator).At(text, text.Length)!;

        Assert.Equal("(connect host [:port 80] [:secure secure])", line.Label);
    }

    [Theory]
    [InlineData("(defn f [&key (a 1 2)] a)")]
    [InlineData("(defn f [&key (a 1 \"one\" \"two\")] a)")]
    public void AnythingElseAfterTheDefaultIsRefused(string definition)
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(definition));

        Assert.Contains("(name default \"description\")", error.Message);
    }

    [Fact]
    public void AnOptionalParameterHasNoDescription()
    {
        using var evaluator = new Evaluator();

        Assert.Throws<EvalException>(() => evaluator.EvalAll("(defn f [&optional (a 1 \"one\")] a)"));
    }
}
