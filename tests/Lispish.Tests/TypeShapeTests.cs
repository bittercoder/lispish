namespace Lispish.Tests;

public class TypeShapeTests
{
    private static string Run(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code) => Assert.Throws<EvalException>(() => Run(code)).Detail;

    [Theory]
    [InlineData("{:city String :street String :zip (Optional String)}", "{:city String :street String :zip (Optional String)}")]
    [InlineData("(Tuple Boolean Int32)", "(Tuple Boolean Int32)")]
    [InlineData("(fn [Int32 & String] Boolean)", "(fn [Int32 & String] Boolean)")]
    [InlineData("(fn [] Nothing)", "(fn [] Nothing)")]
    [InlineData("(Array Byte :min-length 1)", "(Array Byte :min-length 1)")]
    [InlineData("(Map Keyword (List {:id Int32}) :max-length 2)", "(Map Keyword (List {:id Int32}) :max-length 2)")]
    public void A_type_is_read_as_written(string written, string read) =>
        Assert.Equal(read, TypeSyntax.Read(Parser.ParseAll(written)[0]).ToString());

    [Theory]
    [InlineData("(defn f [(a :type {:city String :zip (Optional String)})] (:city a)) (f {:city \"x\"})", "\"x\"")]
    [InlineData("(defn f [(a :type {:city String})] (:city a)) (def m {:city \"x\" :more 1}) (f m)", "\"x\"")]
    [InlineData("(defn f [(a :type (Tuple Boolean Int32))] a) (f [true 1])", "[true 1]")]
    [InlineData("(defn f [s] :returns (Tuple Boolean Int32) (System.Int32:TryParse s)) (f \"12\")", "(true 12)")]
    [InlineData("(defn f [(g :type (fn [Int32] Int32))] (g 1)) (f inc)", "2")]
    [InlineData("(defn f [(a :type (Seq Int32 :min-length 1))] (first a)) (f (System.Linq.Enumerable:Range 3 2))", "3")]
    [InlineData("(deftype Port (Integer :min 1 :max 65535)) (defn f [(p :type Port)] p) (f 80)", "80")]
    [InlineData("(deftype Mode \"How fast.\" (one-of :fast :safe)) (defn f [(m :type Mode)] m) (f :fast)", ":fast")]
    [InlineData("(deftype A {:n Int32}) (deftype B (List A)) (defn f [(x :type B)] (:n (first x))) (f (list {:n 1}))", "1")]
    [InlineData("(deftype P Int32) P", "#<type P>")]
    public void A_value_that_fits_is_taken(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn f [(xs :type (List Int32))] xs) (f (list 1 \"a\"))", "f: item 2 of xs must be Int32, but is \"a\", a String")]
    [InlineData("(defn f [(a :type {:city String})] a) (def m {:city 5}) (f m)", "f: key :city of a must be String, but is 5, an Integer")]
    [InlineData("(defn f [(a :type (List {:id Int32}))] a) (f [1])", "f: a must be (List {:id Int32}), but was given [1], a Vector")]
    [InlineData("(defn f [(a :type (Vector {:id Int32}))] a) (f [{:id 1} {:id \"2\"}])", "f: key :id of item 2 of a must be Int32, but is \"2\", a String")]
    [InlineData("(defn f [(a :type {:city String})] a) (f {})", "f: a is missing the key :city")]
    [InlineData("(defn f [(a :type {:city String})] a) (f {:city \"x\" :citi 1})", "f: the type of a does not allow the key :citi")]
    [InlineData("(defn f [&key (a {:n 1} :type {:n Int32})] a) (f :a {:n 1 :m 2})", "f: the type of a does not allow the key :m")]
    [InlineData("(def (a :type {:n Int32}) {:n 1 :m 2})", "def: the type of a does not allow the key :m")]
    [InlineData("(defn f [(a :type (Tuple Int32 Int32))] a) (f [1])", "f: a must have 2 items, but has 1")]
    [InlineData("(defn f [(a :type (Map Keyword Int32))] a) (f {:x \"1\"})", "f: key :x of a must be Int32, but is \"1\", a String")]
    [InlineData("(defn f [] :returns (List Int32) (list \"a\")) (f)", "f: item 1 of the result must be Int32, but is \"a\", a String")]
    [InlineData("(deftype Address {:city String}) (defn f [(a :type Address)] a) (f 1)", "f: a must be Address, but was given 1, an Integer")]
    [InlineData("(defrecord R [(a :type (List Int32))]) (R (list \"a\"))", "R: item 1 of a must be Int32, but was given \"a\", a String")]
    public void An_error_names_what_does_not_fit(string code, string message) => Assert.Equal(message, Fails(code));

    [Fact]
    public void A_lazy_sequence_is_not_walked() =>
        Assert.Equal("1", Run("(defn f [(a :type (Seq Int32 :min-length 1))] 1) (f (map inc (range 3)))"));
}

public class TypeShapeEditorTests
{
    private static IReadOnlyList<string> Complete(string text)
    {
        using var evaluator = new Evaluator();
        var cursor = text.IndexOf('|');
        return new Completer(evaluator).Complete(text.Remove(cursor, 1), cursor).Items;
    }

    private const string Ship = "(deftype Address {:street String :city String}) (defn ship [(to :type Address)] to) ";
    private const string Inline = "(defn ship [(to :type {:street String :city String}) &key (all :type (List {:id Int32}))] to) ";

    [Theory]
    [InlineData(Ship + "(ship {|", ":street :city")]
    [InlineData(Ship + "(ship {:|})", ":street :city")]
    [InlineData(Ship + "(ship {:city \"x\" |})", ":street")]
    [InlineData(Inline + "(ship {:c|", ":city")]
    [InlineData(Inline + "(ship {} :all [{|", ":id")]
    [InlineData("(def (x :type {:n Int32}) {|", ":n")]
    [InlineData("(defprotocol Show (show [x])) (defn f [(x :type (and Show {:a Integer}))] x) (f {|", ":a")]
    [InlineData("(deftype N {:n Integer}) (defn f [(x :type (and N {:m Integer}))] x) (f {|", ":n :m")]
    public void Keys_of_a_shape_complete_in_a_literal(string text, string keys) =>
        Assert.True(keys.Split(' ').SequenceEqual(Complete(text)), $"{text} -> {string.Join(' ', Complete(text))}");

    [Theory]
    [InlineData("(defn f [(to :type {:zebra Int32})] (:ze|")]
    [InlineData("(defn f [(to :type {:zebra Int32})] (:ze| to))")]
    [InlineData("(deftype A {:zebra Int32}) (defn f [(to :type A)] (:ze|")]
    public void Keys_of_a_shape_complete_after_a_bracket(string text) => Assert.Contains(":zebra", Complete(text));

    [Theory]
    [InlineData("(deftype Port Int32) (defn f [(p :type Po|", "Port")]
    [InlineData("(deftype Port Po|", "PortNumber")]
    [InlineData("(deftype P (Tup|", "Tuple")]
    [InlineData("(defn f [(p :type {:a Str|", "String")]
    [InlineData("(defn f [(p :type (and Str|", "String")]
    [InlineData("(defn f [(p :type (and {:a Integer} {:b Str|", "String")]
    [InlineData("(deftype P (an|", "and")]
    public void Types_complete_in_the_new_places(string text, string offered) =>
        Assert.Contains(offered, Complete(text.StartsWith("(deftype Port Po") ? "(defrecord PortNumber [n]) " + text : text));
}

public class TypeShapeEarlyTests
{
    private const string Ship = "(deftype Address {:street String :city String})\n(defn ship [(to :type Address)] to)\n";

    [Theory]
    [InlineData(Ship + "(ship {:stret \"a\" :city \"b\"})")]
    [InlineData(Ship + "(ship {:street \"a\"})")]
    [InlineData(Ship + "(ship {:street \"a\" :city 5})")]
    [InlineData(Ship + "(ship 1)")]
    [InlineData("(defn f [(xs :type (List Int32))] xs)\n(f 1)")]
    [InlineData("(defn f [(xs :type (Vector {:id Int32}))] xs)\n(f [{:id 1} {:id \"2\"}])")]
    [InlineData("(def (a :type {:n Int32}) {:n 1 :m 2})")]
    public void Check_says_what_running_says(string source)
    {
        using var evaluator = new Evaluator();
        var ran = Assert.Throws<EvalException>(() => evaluator.EvalAll(source)).Diagnostic;
        var found = Assert.Single(LanguageServer.Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source),
            f => f.Code is "wrong-type" or "unknown-type").Whole!;
        Assert.Equal(ran.Title, found.Title);
        Assert.Equal(ran.Primary?.Text, found.Primary?.Text);
        Assert.Equal(ran.Hint, found.Hint);
    }

    [Theory]
    [InlineData(Ship + "(def x \"a\")\n(ship {:street x :city \"b\"})")]
    [InlineData(Ship + "(def k :street)\n(ship {k \"a\" :city \"b\"})")]
    public void Code_in_a_literal_is_not_judged(string source) =>
        Assert.DoesNotContain(LanguageServer.Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source),
            f => f.Code is "wrong-type" or "unknown-type");
}

public class TypeShapeEdgeTests
{
    private static string Fails(string code)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(code)).Detail;
    }

    [Theory]
    [InlineData("(defn f [(a :type (Seq Int32 :min-length 1))] a) (f (new System.Collections.Generic.HashSet<System.String>))", "f: a must be (Seq Int32 :min-length 1)")]
    [InlineData("(defn f [(a :type (or nil {:city String}))] a) (f {:city \"x\" :citi 1})", "f: the type of a does not allow the key :citi")]
    [InlineData("(defrecord R [(a :type {:city String})]) (R {})", "R: a is missing the key :city")]
    [InlineData("(defrecord R [(a :type (Tuple Int32 Int32))]) (R [1])", "R: a must have 2 items, but has 1")]
    [InlineData("(defrecord R [(a :type {:street String :city String})]) (R 1)", "R: a must be {:street String :city String}")]
    public void It_is_refused(string code, string message) => Assert.StartsWith(message, Fails(code));

    private static IEnumerable<string> Codes(string source) =>
        LanguageServer.Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Select(f => f.Code!).Where(c => c is "wrong-type" or "unknown-type");

    [Fact]
    public void An_unknown_type_in_a_deftype_is_reported() => Assert.Equal(["unknown-type"], Codes("(deftype A {:n Strin})"));

    [Theory]
    [InlineData(":Red", false)]
    [InlineData(":Rde", true)]
    public void A_name_for_an_enum_takes_its_members_however_spelled(string given, bool reported) =>
        Assert.Equal(reported, Codes($"(defenum Colour :red :green) (deftype Shade Colour) (defn f [(c :type Shade)] c) (f {given})")
            .Contains("wrong-type"));

    [Fact]
    public void A_deftype_of_itself_does_not_overflow()
    {
        using var evaluator = new Evaluator();
        const string Text = "(deftype A B) (deftype B A) (defn f [(x :type A)] x) (f ";
        new SignatureHelper(evaluator).At(Text, Text.Length);
    }
}
