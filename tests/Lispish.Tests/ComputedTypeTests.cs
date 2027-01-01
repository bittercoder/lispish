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

[LooseByDefault]
public class ComputedTypeCheckTests
{
    private const string Order = "(deftype Order {:id Int32 :total Decimal})\n";

    private static List<Diagnostic> Found(string source) =>
    [
        .. LanguageServer.Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Select(f => f.Whole!)
    ];

    [Theory]
    [InlineData("(deftype C (Pick Order :idd))", "Unknown key")]
    [InlineData("(defn f [(x :type (Get Order :x))] x)", "Unknown key")]
    [InlineData("(defrecord r [a])\n(defn f [(x :type (Omit r :b))] x)", "Unknown key")]
    [InlineData("(deftype C (Pick String :x))", "Bad type")]
    [InlineData("(defn f [(x :type (Omit Order :id))] x)\n(f {:total \"a\"})", "Wrong type")]
    [InlineData("(defn f [(k :type (KeysOf Order))] k)\n(f :totl)", null)]
    public void Check_says_a_mistake_once(string source, string? title)
    {
        var found = Assert.Single(Found(Order + source));
        if (title is not null) Assert.Equal(title, found.Title);
    }

    private const string ToData = """
        (defn to-data [&key (shape :records :type (one-of :records :columns))]
          :returns (match-arg shape :records (List Int32) :columns (Map Keyword Int32))
          (if (= shape :records) (list 1) {:a 1}))
        (defn total [(xs :type (List Int32))] xs)

        """;

    [Theory]
    [InlineData("(total (to-data :shape :columns))", "shape is :columns, so this gives (Map Keyword Int32), not (List Int32)")]
    public void A_call_says_which_case_applied(string call, string label) =>
        Assert.Equal(label, Assert.Single(Found(ToData + call)).Primary?.Text);

    [Theory]
    [InlineData("(total (to-data))")]
    [InlineData("(total (to-data :shape :records))")]
    [InlineData("(defn g [s] (total (to-data :shape s)))")]
    public void A_call_that_may_fit_is_left_alone(string call) => Assert.Empty(Found(ToData + call));

    [Theory]
    [InlineData("(defn f [(x :type (Om|it Order :id))] x)", "Here it is `{:total Decimal}`")]
    [InlineData("(deftype C (Omit Order :id))\n(defn f [(x :type C|)] x)", "Worked out to `{:total Decimal}`")]
    public void Hover_says_the_rule_and_what_it_gives(string source, string said)
    {
        var text = Order + source;
        var cursor = text.IndexOf('|');
        text = text.Remove(cursor, 1);
        using var evaluator = new Evaluator();
        var start = SourceReaders.Of(text).NameStart(cursor);
        var end = cursor;
        while (end < text.Length && char.IsLetterOrDigit(text[end])) end++;
        Assert.Contains(said, new Completer(evaluator).TypedHelp(text[start..end], text, end)!.Doc);
    }
}

public class MatchTypeTests
{
    private const string Element = "(deftype Element<T> (match-type T [E] (List E) E (Vector E) E _ T))\n";

    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData("(Element (List Int32))", "Int32")]
    [InlineData("(Element (Vector String))", "String")]
    [InlineData("(Element String)", "String")]
    [InlineData("(Element (or (List Int32) String))", "(or Int32 String)")]
    [InlineData("(match-type {:id Int64} [E] {:id E} E _ String)", "Int64")]
    public void The_first_pattern_that_fits_wins(string written, string worked) =>
        Assert.Contains($":type \"{worked}\"", Run($"{Element}(defn f [(x :type {written})] x) (signature f)"));

    [Fact]
    public void A_variable_waits_until_it_is_filled() =>
        Assert.Equal("1", Run(Element + "(defn f<T> [(x :type T)] :returns (Element T) (first x)) (f (list 1))"));

    [Theory]
    [InlineData("(defn f [(x :type (Element (List Int32)))] x) (f \"a\")",
        "f: x must be Int32, but was given \"a\", a String. (Element (List Int32)) is Int32, as (List Int32) fits (List E)")]
    [InlineData("(defn f [] :returns (Element String) 1) (f)",
        "f: the result must be String, but is 1, an Integer. (Element String) is String, as String fits no pattern before _")]
    [InlineData("(deftype X (match-type String [E] (List E) E))", "match-type ends with _, so that there is always an answer")]
    [InlineData("(deftype X (match-type String [E] (List E) E Int32 E))", "match-type ends with _, so that there is always an answer")]
    [InlineData("(deftype X (match-type String [E] _ E _ Int32))", "match-type: _ comes last, as it fits every type")]
    [InlineData("(deftype Loop<T> (match-type T [E] (List E) (Loop E) _ T))", "unknown type operator Loop")]
    public void A_mistake_is_said(string code, string message) => Assert.StartsWith(message, Fails(Element + code));

    [Fact]
    public void The_signature_line_shows_the_answer()
    {
        const string text = Element + "(defn f [(x :type (Element (List Int32)))] x)\n(f ";
        using var evaluator = new Evaluator();
        Assert.Equal("(f (x :type Int32))", new SignatureHelper(evaluator).At(text, text.Length)!.Label);
    }
}

public class ComputedTypeEdgeTests
{
    private static List<string> Checked(string source) =>
    [
        .. LanguageServer.Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Select(f => f.Message)
    ];

    private static string Fails(string code)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(code)).Detail;
    }

    [Theory]
    [InlineData("(deftype R (match-arg s :a Int32))", "match-arg is the type of a function's result")]
    [InlineData("(deftype U<S> (Omit S :id))", "Omit cannot take the keys of S, which is a type variable")]
    public void A_type_that_cannot_be_named_is_refused(string code, string message) => Assert.StartsWith(message, Fails(code));

    [Theory]
    [InlineData("(deftype X (match-type String [E] (List E) E))")]
    [InlineData("(defn f [(s :type (one-of :a :b))] :returns (match-arg s :a Int32) 1)")]
    public void Check_says_a_mistake_in_a_match(string source) => Assert.Single(Checked(source));

    [Fact]
    public void A_record_computed_from_itself_is_still_checked() =>
        Checked("(defrecord node [id (parent :type (Get node :id))])\n(node 1 2)");

    [Theory]
    [InlineData("(match-type (fn [Int32] String) [R] (fn [Int32] R) R _ Keyword)", "String")]
    [InlineData("(Pick {:id Int32} :id :id)", "{:id Int32}")]
    public void Patterns_and_keys_are_read(string written, string worked)
    {
        using var evaluator = new Evaluator();
        Assert.Contains($":type \"{worked}\"", evaluator.EvalAll($"(defn f [(x :type {written})] x) (signature f)").ToSyntax());
    }

    [Fact]
    public void Keys_of_a_generic_shape_complete()
    {
        const string text = "(deftype Page<T> {:items (List T) :total Int32})\n(defn f [(p :type Page)] (:to";
        using var evaluator = new Evaluator();
        Assert.Contains(":total", new Completer(evaluator).Complete(text, text.Length).Items);
    }
}
