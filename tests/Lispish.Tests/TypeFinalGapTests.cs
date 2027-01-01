using Lispish.LanguageServer;

namespace Lispish.Tests;

[LooseByDefault]
public sealed class TypeFinalGapTests
{
    private const string Colours = "(defenum Colour :red :green)\n(defn take-all [(cs :type (List Colour))] cs)\n";

    private const string Point = "(defrecord Point [(n :type Integer)])\n";

    private static List<Diagnostic> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is not "unused").Select(f => f.Whole!)
    ];

    [Theory]
    [InlineData("(defn h [(s :type String)] :returns Int32 s)")]
    [InlineData("(defn h [(s :type String)] :returns Int32 s)\n(h \"a\")")]
    [InlineData("(defn h [(v :type (Vector Integer))] :returns String v)")]
    [InlineData("(defn h [(s :type String)] s)\n(defn i [(v :type (Vector Integer))] (h v))")]
    [InlineData(Point + "(defn a [] (Point \"x\"))")]
    [InlineData(Point + "(defn a [(s :type String)] (Point s))")]
    [InlineData(Colours + "(defn b [] (take-all (list :red 4)))")]
    [InlineData(Colours + "(defn b [] (take-all (list :red :blue)))")]
    public void Check_refuses_what_can_never_fit(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defn h [(s :type Integer)] :returns Int32 s)")]
    [InlineData("(defn-async h [(s :type String)] :returns Int32 (<! s))")]
    [InlineData(Point + "(defn a [(n :type Integer)] (Point n))")]
    [InlineData(Colours + "(defn b [] (take-all (list :red :Green)))")]
    [InlineData("(defn h [(v :type (Vector Integer))] :returns (Seq Integer) v)")]
    public void Check_says_nothing_of_what_may_fit(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(-> 1 (two 1) (two 1 2))")]
    [InlineData("(->> 1 (two 1 2))")]
    [InlineData("(-> 1 two)")]
    public void Check_counts_the_arguments_of_a_threaded_step(string call) =>
        Assert.Single(Found("(defn two [a b] a)\n(defn g [] " + call + ")"));

    [Fact]
    public void A_spliced_step_is_not_counted() => Assert.Empty(Found(
        "(defn three [a b c] a)\n(defmacro m [& more] `(-> 1 (three ~@more)))\n(m 2 3)"));

    [Theory]
    [InlineData("(defunion S (A x) (B y) (:members (method N [this] Int32 (match this (A x) 1))))")]
    [InlineData("(defunion S (A x) (B y))\n(defrecord R [(u :type S)] (:members (method M [this] Int32 (match (:u this) (A x) 1))))")]
    [InlineData("(defunion S (A x) (B y))\n(defclass C (method M [this (s S)] Int32 (match s (A x) 1)))")]
    public void Strict_check_covers_a_match_in_a_member(string source) =>
        Assert.Equal("Match does not cover every case", Assert.Single(Found("(language :types :strict)\n" + source)).Title);

    [Fact]
    public void A_list_of_a_type_variable_is_shown_as_it_can_be_written()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn f<A> [(xs :type (List A)) (x :type A)] xs)");
        var line = new SignatureHelper(evaluator).At("(f ", 3)!;
        Assert.Equal("(f (xs :type (List A)) (x :type A))", line.Label);
    }

    [Fact]
    public void An_item_of_an_enum_names_the_enum()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(Colours + "(take-all (list :red :blue))"));
        Assert.Equal("Colour", error.Diagnostic.Expected);
    }

    [Theory]
    [InlineData("(list 1)", "Lispish.List")]
    [InlineData("{:a 1}", "Lispish.MapValue")]
    public void GetType_works_on_a_collection(string code, string type)
    {
        using var evaluator = new Evaluator();
        Assert.Equal(type, evaluator.EvalAll($"(str (.GetType {code}))").ToString()!.Trim('"'));
    }

    [Fact]
    public void A_union_whose_members_fail_cannot_be_made()
    {
        using var evaluator = new Evaluator();
        Assert.Throws<EvalException>(() => evaluator.EvalAll(
            "(defunion S (A x) (B y) (:members (method N [this] Int32 1) (method N [this] Int32 2)))"));
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(A 1)"));
        Assert.Contains("the members of its union failed", error.Message);
    }

    [Theory]
    [InlineData("(defn f [(mode :type Mode) &key path] (declare (only path :when mode :read-write)) 1)\n(f :ReadWrite |")]
    [InlineData("(defn f [(mode :type Mode) &key path] (declare (only path :when mode :ReadWrite)) 1)\n(f :read-write |")]
    [InlineData("(defn f [(mode :type (or Mode nil)) &key path] (declare (only path :when mode :read-write)) 1)\n(f :ReadWrite |")]
    public void A_rule_hint_finds_an_enum_however_it_is_spelled(string source)
    {
        using var evaluator = new Evaluator();
        var text = "(defenum Mode :ReadWrite :Read)\n" + source;
        var line = new SignatureHelper(evaluator).At(text.Replace("|", ""), text.IndexOf('|'))!;
        Assert.Contains(":path", line.Label);
    }
}
