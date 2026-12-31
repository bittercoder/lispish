namespace Lispish.Tests;

public class ComputedTypeTests
{
    private const string Order = "(deftype Order {:id Int32 :total Decimal :note (Optional String)})\n";

    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData("(Pick Order :id :note)", "{:id Int32 :note (Optional String)}")]
    [InlineData("(Omit Order :id)", "{:total Decimal :note (Optional String)}")]
    [InlineData("(Partial (Omit Order :id))", "{:total (Optional Decimal) :note (Optional String)}")]
    [InlineData("(Merge Order {:id String :tag Keyword})", "{:id String :total Decimal :note (Optional String) :tag Keyword}")]
    [InlineData("(Merge {:a Int32} {:a (Optional String)})", "{:a (or Int32 String)}")]
    [InlineData("(Get Order :total)", "Decimal")]
    [InlineData("(Get Order :note)", "(or String nil)")]
    [InlineData("(KeysOf Order)", "(one-of :id :total :note)")]
    [InlineData("(List (Pick Order :id))", "(List {:id Int32})")]
    public void A_computed_type_is_worked_out(string written, string worked) =>
        Assert.Contains($":type \"{worked}\"", Run($"{Order}(defn f [(x :type {written})] x) (signature f)"));

    [Fact]
    public void A_record_is_the_shape_of_its_fields() =>
        Assert.Contains(":type \"{:title String :pages Int32}\"", Run(
            "(defrecord book [(title :type String) (pages :type Int32) isbn]) (defn f [(x :type (Omit book :isbn))] x) (signature f)"));

    [Theory]
    [InlineData("(deftype C (Partial (Omit Order :id))) (defn f [(c :type C)] c) (f {:total 2.5M})", "{:total 2.5M}")]
    [InlineData("(defn f [(k :type (KeysOf Order))] k) (f :total)", ":total")]
    public void A_value_that_fits_is_taken(string code, string expected) => Assert.Equal(expected, Run(Order + code));

    [Theory]
    [InlineData("(defn f [(k :type (KeysOf Order))] k) (f :totl)", "f: k must be one of :id, :total or :note, but was given :totl")]
    [InlineData("(deftype C (Pick Order :idd))", "Pick: the shape has no key :idd")]
    [InlineData("(deftype C (Get Order :x))", "Get: the shape has no key :x")]
    [InlineData("(deftype C (Pick String :x))", "Pick takes the keys of a shape, and String has none")]
    [InlineData("(deftype C (Pick Order))", "(Pick Order) is not a type")]
    [InlineData("(deftype C (Get Order :id :total))", "(Get Order :id :total) is not a type")]
    [InlineData("(deftype C (Merge Order))", "(Merge Order) is not a type")]
    [InlineData("(deftype C (KeysOf {}))", "KeysOf: the shape has no keys")]
    public void A_mistake_is_said(string code, string message) => Assert.StartsWith(message, Fails(Order + code));

    private const string ToData = """
        (defn to-data [&key (shape :records :type (one-of :records :columns))]
          :returns (match-arg shape :records (List Int32) :columns (Map Keyword Int32))
          (if (= shape :records) (list 1) {:a 1}))

        """;

    [Theory]
    [InlineData("(to-data)", "(1)")]
    [InlineData("(to-data :shape :columns)", "{:a 1}")]
    public void A_result_that_depends_on_an_argument_is_taken(string call, string expected) =>
        Assert.Equal(expected, Run(ToData + call));

    [Theory]
    [InlineData("(defn f [shape] :returns (match-arg shape :a Int32 :b String) 1) (f :b)",
        "f: the result must be String, but is 1, an Integer. shape is :b")]
    [InlineData("(defn f [shape] :returns (match-arg shape :a Int32 :b String) true) (f (first (list :z)))",
        "f: the result must be (or Int32 String), but is true, a Boolean")]
    [InlineData("(defn f [shape] :returns (match-arg shap :a Int32) 1)", "match-arg: f has no parameter shap")]
    [InlineData("(defn f [(s :type (one-of :a :b))] :returns (match-arg s :a Int32) 1)", "match-arg: no case says what :b gives")]
    [InlineData("(defn f [(s :type (one-of :a))] :returns (match-arg s :a Int32 :c String) 1)", "match-arg: s is never :c")]
    [InlineData("(defn f [s] :returns (match-arg s :a) 1)", "(match-arg s :a) is not a type")]
    [InlineData("(defn f [(s :type (match-arg s :a Int32))] 1)", "match-arg is the type of a function's result")]
    [InlineData("(defn f [s] :returns (List (match-arg s :a Int32)) 1)", "match-arg is the type of a function's result")]
    public void The_case_that_applied_is_said(string code, string message) => Assert.StartsWith(message, Fails(code));
}

public class ComputedTypeEditorTests
{
    private const string Order = "(deftype Order {:id Int32 :total Decimal})\n";

    private static (Evaluator, string, int) At(string source)
    {
        var cursor = source.IndexOf('|');
        return (new Evaluator(), source.Remove(cursor, 1), cursor);
    }

    private static IReadOnlyList<string> Complete(string source)
    {
        var (evaluator, text, cursor) = At(source);
        using (evaluator) return new Completer(evaluator).Complete(text, cursor).Items;
    }

    private static SignatureLine? Line(string source)
    {
        var (evaluator, text, cursor) = At(source);
        using (evaluator) return new SignatureHelper(evaluator).At(text, cursor);
    }

    [Theory]
    [InlineData(Order + "(defn f [(x :type (Pick Order |", ":id :total")]
    [InlineData(Order + "(defn f [(x :type (Pick Order :id |))] x)", ":total")]
    [InlineData(Order + "(defn f [(x :type (Omit Order :|))] x)", ":id :total")]
    [InlineData(Order + "(defn f [(x :type (Get Order |", ":id :total")]
    [InlineData(Order + "(defn f [(x :type (Partial Order))] x)\n(f {|", ":id :total")]
    [InlineData(Order + "(defn f [(x :type (Omit Order :id))] x)\n(f {|", ":total")]
    [InlineData(Order + "(defn f [(x :type (KeysOf Order))] x)\n(f |", ":id :total")]
    [InlineData("(defrecord r [a b])\n(defn f [(x :type (KeysOf r))] x)\n(f |)", ":a :b")]
    [InlineData("(defn f [(s :type (one-of :a :b))] :returns (match-arg |", "s")]
    [InlineData("(defn f [(s :type (one-of :a :b))] :returns (match-arg s |", ":a :b")]
    [InlineData("(defn f [(s :type (one-of :a :b))] :returns (match-arg s :a Int32 |))] 1)", ":b")]
    public void Keys_complete(string source, string keys) =>
        Assert.True(keys.Split(' ').SequenceEqual(Complete(source)), $"{source} -> {string.Join(' ', Complete(source))}");

    [Theory]
    [InlineData(Order + "(defn f [(x :type (Omit Order :id))] x)\n(f |")]
    [InlineData(Order + "(defn f [(x :type (Omit Order :id))] x)\n(f |)")]
    public void The_signature_line_shows_the_worked_out_type(string source) =>
        Assert.Equal("(f (x :type {:total Decimal}))", Line(source)!.Label);

    private const string ToData =
        "(defn to-data [&key (shape :records :type (one-of :records :columns))]\n  :returns (match-arg shape :records (List Int32) :columns (Map Keyword Int32))\n  shape)\n";

    [Theory]
    [InlineData("(to-data :shape :columns |", "Returns (Map Keyword Int32), as shape is :columns.")]
    [InlineData("(to-data :shape :columns |)", "Returns (Map Keyword Int32), as shape is :columns.")]
    [InlineData("(to-data |)", "Returns (or (List Int32) (Map Keyword Int32)), from (match-arg shape :records (List Int32) :columns (Map Keyword Int32)).")]
    public void The_hint_shows_the_case(string call, string said) => Assert.Contains(said, Line(ToData + call)!.Result);
}
