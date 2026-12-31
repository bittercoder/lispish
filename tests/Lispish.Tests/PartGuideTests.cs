namespace Lispish.Tests;

public class PartGuideTests
{
    private static readonly PartGuides Guides = new(
    [
        ("pick", new PartGuide("[clause...]", "Each clause is a test and what it gives.",
            new CallShape("(test result...)", "The result is given where the test is true."),
            new CallShape("('otherwise result)", "Given where no test is true."),
            new CallShape("(:each [name value ...])", null, new PartGuide("[name value ...]",
                "A vector of names and values in turn.", new CallShape("[name value ...]", "Names and their values in turn."))))),
    ]);

    private static SignatureLine At(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defmacro pick [& clauses] (declare (shape & clause)) nil)");
        var cursor = source.IndexOf('|');
        return new SignatureHelper(evaluator) { Guides = Guides }.At(source.Remove(cursor, 1), cursor)!;
    }

    private static string Current(SignatureLine line)
    {
        var (start, end) = line.Parameters[line.Active];
        return line.Label[start..end];
    }

    [Theory]
    [InlineData("(pick (|", "(test result...)", "test", "The result is given where the test is true.")]
    [InlineData("(pick (a 1) (b |", "(test result...)", "result...", "The result is given where the test is true.")]
    [InlineData("(pick (b 1 2 3 |", "(test result...)", "result...", "The result is given where the test is true.")]
    [InlineData("(pick (a 1) (otherwise |", "(otherwise result)", "result", "Given where no test is true.")]
    [InlineData("(pick (:each [a 1 b |", "[name value ...]", "value", "Names and their values in turn.")]
    public void TheShapeOfAPartIsShownAsALine(string source, string label, string current, string hint)
    {
        var line = At(source);
        Assert.Equal(label, line.Label);
        Assert.Equal(current, Current(line));
        Assert.Equal(hint, line.Hint);
    }

    [Theory]
    [InlineData("(let |", "(let [name value...] body...)", "A vector of names and values in turn")]
    [InlineData("(let [x |", "[name value ...]", "An expression")]
    [InlineData("(let [x 1 |", "[name value ...]", "A name, or a vector")]
    [InlineData("(defgeneric show [|", "[parameter... [&optional parameter...] [&key parameter...] [& rest]]", "A parameter is name")]
    [InlineData("(defgeneric show [(x |", "(name [:type type])", "A value of another type")]
    public void TheWorkedExamplesAreShown(string source, string label, string hint)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        var line = new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor)!;
        Assert.Equal(label, line.Label);
        Assert.StartsWith(hint, line.Hint);
    }

    [Theory]
    [InlineData("(try x (catch |", "(catch pattern name [:when test] body...)")]
    [InlineData("(try x (catch (|", "(Type [:Property value]...)")]
    [InlineData("(try x (finally |", "(finally body...)")]
    [InlineData("(select ((<! c) v v) (|", "(test binding body...)")]
    [InlineData("(select ((>! |", "(>! channel value)")]
    [InlineData("(receive x x (after |", "(after milliseconds body...)")]
    [InlineData("(defrecord a [x (|", "(name :type Type)")]
    [InlineData("(defunion a (b x) (|", "(case field...)")]
    [InlineData("(mutable-dict (string int) (|", "(key value)")]
    [InlineData("(defenum Colour (|", "(keyword \"description\")")]
    [InlineData("(defenum Colour \"Paint.\" :red (|", "(keyword \"description\")")]
    [InlineData("(defclass C (property X String (set [|", "[this value]")]
    public void TheClausesAndPartsOfDefinitionsAreShown(string source, string label)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        Assert.Equal(label, new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor)!.Label);
    }

    [Theory]
    [InlineData("(receive x x |", "(receive [pattern result]... [(after milliseconds body...)])", "[pattern result]...")]
    [InlineData("(receive x x (|", "(receive [pattern result]... [(after milliseconds body...)])", "[pattern result]...")]
    [InlineData("(or-else (a) (b) (|", "(or-else branch other... [(after milliseconds body...)])", "other...")]
    [InlineData("(try (a) (|", "(try body... (catch pattern name [:when test] body...)... (finally body...))", "body...")]
    [InlineData("(try x (catch System.Exception e 1) (|", "(try body... (catch pattern name [:when test] body...)... (finally body...))", "(catch pattern name [:when test] body...)...")]
    public void OneMoreOfWhatRepeatsIsNotTheOptionalListAfterIt(string source, string label, string current)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        var line = new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor)!;
        Assert.Equal(label, line.Label);
        Assert.Equal(current, Current(line));
    }

    [Fact]
    public void TheTargetsOfAMetadataKeyAreOffered()
    {
        using var evaluator = new Evaluator();
        var source = "(defmeta owner [] :on #{:enum-";
        Assert.Contains(":enum-value", new Completer(evaluator).Complete(source, source.Length).Items);
    }

    [Theory]
    [InlineData("(defgeneric show [(x ", "(name [:type type])", "[parameter... [&optional parameter...] [&key parameter...] [& rest]]")]
    [InlineData("(let [a (inc 1)", "[name value ...]", null)]
    [InlineData("(let [x ($ \"{(inc ", "[name value ...]", "[name value ...]")]
    public void EachPartLineIsShownOnce(string source, string shown, string? never)
    {
        using var evaluator = new Evaluator();
        var labels = new SignatureHelper(evaluator).Enclosing(source, source.Length).Select(l => l.Label).ToList();
        if (never == shown) Assert.Single(labels, shown);
        else
        {
            Assert.Contains(shown, labels);
            if (never is not null) Assert.DoesNotContain(never, labels);
        }
    }
}
