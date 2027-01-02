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
            foreach (var form in Parser.ParseAll(entry.Example.StartsWith("(def", StringComparison.Ordinal)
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

    // A bare type that can take bounds says how they are written.
    [Theory]
    [InlineData("(defn f [(x :type Integer|)] x)", "Integer", "(Integer [:min n] [:max n])")]
    [InlineData("(defn f [(x :type String|", "String", "(String [:min-length n] [:max-length n] [:matches pattern])")]
    [InlineData("(defrecord Integer [x])\n(defn f [(x :type Integer|)] x)", "Integer", "(defrecord Integer [x])")]
    public void A_bare_type_has_the_signature_of_its_bracketed_form(string source, string name, string? signature)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');

        var help = new Completer(evaluator).Help(name, source.Remove(cursor, 1), cursor);

        Assert.Equal(signature, help?.Signature);
    }

    [Theory]
    [InlineData("(defn f [(x :type (Integer :min |", ":min")]
    [InlineData("(defn f [(x :type (Integer :min |))] x)", ":min")]
    [InlineData("(defn f [(x :type (String :min-length 1 :max-length 2|))] x)", ":max-length")]
    public void A_constraint_has_its_card_while_its_value_is_written(string source, string name)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');

        var help = new Completer(evaluator).Help(name, source.Remove(cursor, 1), cursor);

        Assert.Equal("constraint", help?.Kind);
    }

    [Theory]
    [InlineData("(defn f [(x :type (one-of :min |))] x)")]
    [InlineData("(defn f [(x :type (suggest :min |))] x)")]
    [InlineData("(defn f [(r :type {:min| Integer})] r)")]
    [InlineData("(deftype R {:min Integer})\n(defn f [(r :type (Pick R :min|))] r)")]
    public void A_value_of_a_set_is_no_constraint(string source)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');

        var help = new Completer(evaluator).Help(":min", source.Remove(cursor, 1), cursor);

        Assert.NotEqual("constraint", help?.Kind);
    }

    [Theory]
    [InlineData("(defn f [(n :type Integer)] n)", "(defn f [(n :type Integer)]")]
    [InlineData("(defn f [x] :returns Integer x)", "(defn f [x] :returns Integer")]
    [InlineData("(defn f\n  \"Doc.\"\n  [x & more]\n  x)", "(defn f [x & more]")]
    [InlineData("(defn f<A> [(x :type A)] :returns A x)", "(defn f<A> [(x :type A)] :returns A")]
    [InlineData("(defn f [x\n  (+ x 1)", "(defn f [x")]
    public void A_function_of_the_programs_own_is_shown_by_its_header(string definition, string header)
    {
        using var evaluator = new Evaluator();

        var help = new Completer(evaluator).Help("f", definition);

        Assert.Equal(header, help?.Signature);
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

    private static IReadOnlyList<string> Offered(string source, string setup = "")
    {
        using var evaluator = new Evaluator();
        foreach (var form in Parser.ParseAll(setup)) evaluator.Eval(form);
        var cursor = source.IndexOf('|');
        return new Completer(evaluator).Complete(source.Remove(cursor, 1), cursor).Items;
    }

    [Theory]
    [InlineData("(defn f [(n :type (where Integer (fn [x] (mod x |")]
    [InlineData("(defn f [(n :type (where Integer (fn [x] (mod x |)) \"even\"))] n)")]
    public void The_test_of_a_where_is_code(string source) => Assert.StartsWith("(mod ", At(source)!.Label);

    [Theory]
    [InlineData("(defn f [(n :type (where Integer (fn [x] (or str|")]
    [InlineData("(defn f [(n :type (where Integer (fn [x] (or str|)) \"even\"))] n)")]
    public void Names_complete_in_the_test_of_a_where(string source) => Assert.Contains("string?", Offered(source));

    [Theory]
    [InlineData("(chan 1 |")]
    [InlineData("(chan 1 |)")]
    public void The_hint_of_chan_names_what_is_written(string source) => Assert.Equal("policy: :drop  :slide", At(source)!.Hint);

    [Theory]
    [InlineData("(f :|", ":a :b :c")]
    [InlineData("(f :c|)", ":c")]
    public void Each_set_of_a_union_is_offered(string source, string values)
    {
        var found = Offered(source, "(defn f [(x :type (or (one-of :a :b) (one-of :cc :c)))] x)");

        Assert.All(values.Split(' '), value => Assert.Contains(value, found));
    }

    [Theory]
    [InlineData("(def k :zed)\n(f :z|")]
    [InlineData("(def k :zed)\n(f :z|)")]
    public void A_union_with_another_type_leaves_other_keywords(string source) =>
        Assert.Contains(":zed", Offered(source, "(defn f [(x :type (or (one-of :a) Keyword))] x)"));

    [Theory]
    [InlineData("(def k :fast)\n(defn f [&key (mode :fa|")]
    [InlineData("(def k :fast)\n(defn f [&key (mode :fa|)] mode)")]
    public void A_keyword_default_of_an_untyped_parameter_completes(string source) => Assert.Contains(":fast", Offered(source));

    [Theory]
    [InlineData("(defn f [(r :type Ref|")]
    [InlineData("(defn f [(r :type Ref|)] r)")]
    public void A_record_is_not_described_as_the_built_in_type_of_its_name(string source)
    {
        using var evaluator = new Evaluator();
        foreach (var form in Parser.ParseAll("(defrecord Ref [id])")) evaluator.Eval(form);
        var cursor = source.IndexOf('|');

        var help = new Completer(evaluator).Help("Ref", source.Remove(cursor, 1), cursor);

        Assert.NotEqual("A reference.", help?.Doc);
    }

    [Theory]
    [InlineData("(defn f [(x :type (Integer :min -10))] x)")]
    [InlineData("(defn f [(x :type (Integer :min -10")]
    public void A_negative_bound_is_not_coloured_as_a_type(string source) =>
        Assert.DoesNotContain(Style.Type, Highlighter.Classify(source)[source.IndexOf('-')..]);
}
