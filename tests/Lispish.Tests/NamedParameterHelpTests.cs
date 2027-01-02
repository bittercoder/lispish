using Lispish;

namespace Lispish.Tests;

public class NamedParameterHelpTests
{
    private const string Connect = "(defn connect [host &key (port 80) secure] host)\n";

    private static SignatureLine Signature(string source, string? before = null)
    {
        using var evaluator = new Evaluator();
        if (before is not null) evaluator.EvalAll(before);
        var cursor = source.IndexOf('|');
        return new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor)!;
    }

    private static Completions Complete(string source)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        return new Completer(evaluator).Complete(source.Remove(cursor, 1), cursor);
    }

    [Theory]
    [InlineData("(defn wait [(s :type Double :accepts (:type String |", 0)]
    [InlineData("(defn wait [(s :type Double :accepts (:type String :converter |", 1)]
    [InlineData("(defn wait [(s :type Double :accepts [(:type String |", 0)]
    public void A_conversion_after_accepts_says_how_it_is_written(string source, int part)
    {
        var line = Signature(source);
        Assert.Equal("(:type type :converter function)", line.Label);
        Assert.Equal(part, line.Active);
    }

    [Theory]
    [InlineData("(connect |", 0)]
    [InlineData("(connect \"a\" |", 1)]
    [InlineData("(connect \"a\" :port |", 1)]
    [InlineData("(connect \"a\" :secure |", 2)]
    [InlineData("(connect \"a\" :secure true|", 2)]
    [InlineData("(connect \"a\" :sec|", 2)]
    [InlineData("(connect \"a\" :po|", 1)]
    [InlineData("(connect \"a\" :secure true |", 1)]
    public void TheOptionBeingWrittenIsTheCurrentPart(string source, int active)
    {
        var line = Signature(Connect + source);

        Assert.Equal("(connect host [:port 80] [:secure secure])", line.Label);
        Assert.Equal(active, line.Active);
    }

    [Fact]
    public void AFunctionOfTheSessionShowsItsOptions() =>
        Assert.Equal("(connect host [:port 80] [:secure secure])", Signature("(connect |", Connect).Label);

    [Fact]
    public void OptionsTakeThePlaceOfTheListThatHoldsThem() =>
        Assert.Equal("(chart frame [:title title] [:width 600])",
            Signature("(defn chart [frame & options &key title (width 600)] frame)\n(chart |").Label);

    [Fact]
    public void ACallThatPassesArgumentsOnShowsTheOptions() =>
        Assert.Equal("(spawn connect host [:port 80] [:secure secure])", Signature(Connect + "(spawn connect |").Label);

    [Theory]
    [InlineData("(connect \"a\" :|")]
    [InlineData("(spawn connect \"a\" :|")]
    public void TheOptionsAreCompleted(string source)
    {
        var found = Complete(Connect + source);

        Assert.Contains(":port", found.Items);
        Assert.Contains(":secure", found.Items);
        Assert.Equal("[:port 80]", found.Details![found.Items.ToList().IndexOf(":port")]);
    }
}
