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
    [InlineData("(defunion a (b x) (|", "(case field... [:as type])")]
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
    [InlineData("(for [x xs :when a y |", "collection")]
    [InlineData("(for [x xs :when a y ys |", "name")]
    [InlineData("(doseq [x xs :when |", "[:when test]")]
    [InlineData("(for [x xs :wh|", "[:when test]")]
    [InlineData("(doseq [x xs :let [a |", "value")]
    [InlineData("(dotimes [i 3 a b |", "result...")]
    [InlineData("(declare-dotnet System.Math (member Abs |", "[parameter...]")]
    [InlineData("(declare-dotnet System.Math :effect |", "[:effect effect]")]
    [InlineData("(defconstraint c :on Integer [] :check |", "(fn [value parameter...] ...)")]
    [InlineData("(defconstraint c :on Integer [] :check even? :error |", "(fn [value parameter...] message)")]
    [InlineData("(defclass A (method f [this |", "parameter...")]
    [InlineData("(defmethod g [(x |", "type")]
    public void ThePartOfABindingOrParameterListIsTheOneAtTheCursor(string source, string current)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        Assert.Equal(current, Current(new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor)!));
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

    [Theory]
    [InlineData("(names |", "(names [:kind...] [option...])", "Kinds to list")]
    [InlineData("(names :function |", "(names [:kind...] [option...])", "More kinds")]
    [InlineData("(types :record |", "(types [namespace-or-module] [:recursive] [option...])", "Kinds such as")]
    [InlineData("(namespaces :match |", "(namespaces [namespace] [:recursive] [option...])", "Any of :match")]
    [InlineData("(require \"a.lsp\" :rename (|", "((name other)...)", "A referred name")]
    [InlineData("(module m (|", "(export name...)", "The names that a file")]
    [InlineData("(flow work (|", "(id [doc] descriptor :in ref...)", "The name by which")]
    [InlineData("(flow work (on-error a :then |", "(on-error id [:retry n] [:backoff b] [:then action])", "One of :fail-flow")]
    [InlineData("(defserver s (call |", "(call pattern state [:returns type] body...)", "A match pattern")]
    [InlineData("(fstr (:each |", "(:each [name coll] part...)", "A name for each item")]
    [InlineData("($ [n 1] |", "($ [binding...] [:culture culture] template)", null)]
    [InlineData("(chan 1 |", "(chan [n [:drop | :slide]])", "policy: :drop  :slide")]
    [InlineData("(dosync :isolation |", "(dosync [:isolation level] body...)", "isolation: :snapshot")]
    [InlineData("(check-arg x (f x) \"y\" :confidence |", "(check-arg parameter test expected [option...])", "confidence: :certain")]
    public void TheGuidesOfTheLibraryAreShown(string source, string label, string? hint)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        var line = new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor)!;
        Assert.Equal(label, line.Label);
        if (hint is not null) Assert.StartsWith(hint, line.Hint);
    }

    [Theory]
    [InlineData("(defn with [r & changes] r)", "(with r |")]
    [InlineData("(defn rename [a & names] a)", "(rename 1 |")]
    [InlineData("(defmacro flow [name & clause] nil)", "(flow work (|")]
    public void TheProgramsOwnNameHasNoGuideOfTheLibrary(string own, string source)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(own);
        var cursor = source.IndexOf('|');
        var line = new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor);
        Assert.Null(line?.Hint);
        Assert.DoesNotContain("descriptor", line?.Label ?? "");
    }

    [Fact]
    public void AFunctionOfTheProgramsModuleHasNoGuideOfTheLibraryByAnAlias()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var file = Path.Combine(folder, "geo.lsp").Replace('\\', '/');
        File.WriteAllText(file, "(module geo (export with)) (defn with [r & changes] r)");
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"(require \"{file}\" :as g)");
        Assert.Null(new SignatureHelper(evaluator).At("(g/with r ", 10)!.Hint);
        Directory.Delete(folder, recursive: true);
    }
}
