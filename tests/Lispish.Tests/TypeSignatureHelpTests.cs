namespace Lispish.Tests;

// The signature line, its hint and the doc cards, for sets of values and for the writing of types.
public class TypeSignatureHelpTests
{
    private const string Paint = "(defenum Colour :red (:green \"go\"))\n(defn paint [(c :type Colour)] c)\n";

    private static SignatureLine? At(string source)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        return new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor);
    }

    [Theory]
    [InlineData("(supervisor |", "strategy: :one-for-one  :one-for-all  :rest-for-one", 0)]
    [InlineData("(supervisor |)", "strategy: :one-for-one  :one-for-all  :rest-for-one", 0)]
    [InlineData("(supervisor :|", "strategy: :one-for-one  :one-for-all  :rest-for-one", 0)]
    [InlineData("(supervisor :|)", "strategy: :one-for-one  :one-for-all  :rest-for-one", 0)]
    [InlineData(Paint + "(paint |", "c: :red  :green", 0)]
    [InlineData(Paint + "(paint |)", "c: :red  :green", 0)]
    [InlineData("(sharing-check |", "mode: :off  :warn  :strict", 0)]
    [InlineData("(sharing-check |)", "mode: :off  :warn  :strict", 0)]
    [InlineData("(dosync :isolation |", "isolation: :snapshot  :serializable", 0)]
    [InlineData("(dosync :isolation |)", "isolation: :snapshot  :serializable", 0)]
    [InlineData("(spawn supervisor |", "strategy: :one-for-one  :one-for-all  :rest-for-one", 1)]
    [InlineData("(spawn supervisor |)", "strategy: :one-for-one  :one-for-all  :rest-for-one", 1)]
    public void The_hint_lists_the_values(string source, string hint, int active)
    {
        var line = At(source)!;

        Assert.Equal(hint, line.Hint);
        Assert.Equal(active, line.Active);
    }

    [Theory]
    [InlineData("(defn f [(x :type (Integer |", "(Integer [:min n] [:max n])")]
    [InlineData("(defn f [(x :type (Integer |))] x)", "(Integer [:min n] [:max n])")]
    [InlineData("(defn f [(x :type (or |", "(or type type...)")]
    [InlineData("(defn f [(x :type (or |))] x)", "(or type type...)")]
    [InlineData("(defn f [(x :type (where |", "(where type test description)")]
    [InlineData("(defn f [(x :type (where |))] x)", "(where type test description)")]
    [InlineData("(defn f [(x :type (List (String |", "(String [:min-length n] [:max-length n] [:matches pattern])")]
    [InlineData("(defn f [(x :type (List (String |)))] x)", "(String [:min-length n] [:max-length n] [:matches pattern])")]
    public void A_type_operator_has_a_signature_line(string source, string label) => Assert.Equal(label, At(source)!.Label);

    [Fact]
    public void Every_type_operator_has_a_signature_a_doc_and_an_example_that_runs()
    {
        foreach (var name in TypeSyntax.Operators)
        {
            var entry = TypeHelp.Operators[name];
            Assert.StartsWith($"({name} ", entry.Signature);
            Assert.NotEmpty(entry.Doc);
            using var evaluator = new Evaluator();
            foreach (var form in Parser.ParseAll(entry.Example.StartsWith("(defn", StringComparison.Ordinal)
                         ? entry.Example : $"(defn f [(x :type {entry.Example})] x)"))
                evaluator.Eval(form);
        }

        Assert.All(BuiltInType.All.Keys, name => Assert.NotNull(TypeHelp.DocOf(name)));
    }

    // The cursor is on the name, as it is for hover and for the card of a suggestion.
    [Theory]
    [InlineData("(defn f [(x :type Integer|)] x)", "Integer", "A whole number of any size.")]
    [InlineData("(defn f [(x :type Integer|", "Integer", "A whole number of any size.")]
    [InlineData("(defn f [(x :type (or| String nil))] x)", "or", "A value of any one of the types.")]
    [InlineData("(defn f [(x :type (or|", "or", "A value of any one of the types.")]
    [InlineData("(supervisor :one-for-all| (list))", ":one-for-all", "ends the others too and restarts all")]
    [InlineData("(supervisor :one-for-all|", ":one-for-all", "ends the others too and restarts all")]
    public void The_doc_card_is_about_the_type_or_the_value(string source, string name, string doc)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');

        var help = new Completer(evaluator).Help(name, source.Remove(cursor, 1), cursor);

        Assert.StartsWith(doc, help?.Doc);
    }

    [Theory]
    [InlineData("(chan 1 :drop |")]
    [InlineData("(defn f [host &key port secure] host)\n(f \"a\" :port 1 :|")]
    [InlineData("(defn f [host &key port secure] host)\n(f \"a\" :port 1 :|)")]
    public void A_key_already_written_is_not_offered_again(string source)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');

        var found = new Completer(evaluator).Complete(source.Remove(cursor, 1), cursor);

        Assert.DoesNotContain(":port", found.Items);
    }
}
