using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What <c>defconstraint</c> declares, when a program runs.</summary>
[LooseByDefault]
public sealed class ConstraintTests
{
    private const string Multiple =
        "(defconstraint multiple-of \"A multiple.\" :on Integer [(n :type Integer)]\n"
        + "  :check (fn [value n] (= 0 (mod value n)))\n"
        + "  :error (fn [value n] (str \"has to be a multiple of \" n)))\n";

    private static string Fails(string code)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(code)).Detail;
    }

    private static string Value(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    [Theory]
    [InlineData("(defn f [(x :type (Integer :multiple-of 5 :min 1))] x) (f 10)", "10")]
    [InlineData("(deftype Age Integer) (defn f [(x :type (Age :min 3))] x) (f 4)", "4")]
    [InlineData("(defconstraint among :on String [(all :type (Vector String))] :check (fn [v all] true) :error (fn [v & more] \"is refused\")) (defn f [(x :type (String :among [\"a\"]))] x) (f \"a\")", "\"a\"")]
    [InlineData("(deftype Even (Integer :multiple-of 2)) (defn f [(x :type (List Even))] (count x)) (f (list 2 4))", "2")]
    [InlineData("(defconstraint short :on [String List] [] :check (fn [v] (< (count v) 3)) :error (fn [v & more] \"is refused\")) (defn f [(x :type (String :short))] x) (f \"ab\")", "\"ab\"")]
    [InlineData("(defrecord Order [total]) (defconstraint paid :on Order [] :check (fn [o] true) :error (fn [v & more] \"is refused\")) (defn f [(x :type (Order :paid))] 1) (f (Order 1))", "1")]
    [InlineData("(deftype Even (Integer :multiple-of 2)) (defconstraint small :on Even [] :check (fn [v] true) :error (fn [v & more] \"is refused\")) (defn f [(x :type (Even :small))] x) (f 2)", "2")]
    [InlineData("(deftype Side (one-of :l :r)) (defconstraint left :on Side [] :check (fn [v] true) :error (fn [v & more] \"is refused\")) (defn f [(x :type (Side :left))] x) (f :l)", ":l")]
    public void A_value_that_the_check_takes_is_taken(string code, string value) =>
        Assert.Equal(value, Value(Multiple + code));

    [Theory]
    [InlineData("(defconstraint divides :on Integer [(n :type Integer)] :check (fn [v n] (= 0 (mod n v))) :error (fn [v & more] \"is refused\")) (defn f [(x :type (Integer :min 1 :divides 100))] x) (f 0)", "f: x must be (Integer :min 1 :divides 100), but was given 0, an Integer")]
    [InlineData("(defrecord O [(n :type (Integer :multiple-of 6))]) (O 7)", "O: n has to be a multiple of 6, but was given 7, an Integer")]
    [InlineData("(defrecord O [(n :type (Integer :mni 0))])", "(Integer :mni 0) is not a type")]
    [InlineData("(deftype Name String) (defn f [(x :type (Name :min 1))] x)", ":min bounds a number, and Name is not one")]
    [InlineData("(defn f [(x :type (Integer :multiple-of 5))] x) (f 7)", "f: x has to be a multiple of 5, but was given 7, an Integer")]
    [InlineData("(def (x :type (or (Integer :multiple-of 2) nil)) 3)", "def: x has to be a multiple of 2, or be nil, but was given 3, an Integer")]
    [InlineData("(defn f [x] :returns (Integer :multiple-of 2) x) (f 1)", "f: the result has to be a multiple of 2, but is 1, an Integer")]
    [InlineData("(defn f [(x :type (List (Integer :multiple-of 2)))] x) (f (list 2 3))", "f: item 2 of x has to be a multiple of 2, but is 3, an Integer")]
    [InlineData("(defconstraint yes :on Integer [] :check (fn [v] false) :error (fn [v & more] \"is refused\")) (defn f [(x :type (Integer :yes))] x) (f 1)", "f: x is refused, but was given 1, an Integer")]
    [InlineData("(defn f [(x :type (Int32 :min 5))] x) (f 1)", ":min bounds a number, and Int32 is not one")]
    [InlineData("(defn f [(x :type (String :multiple-of 2))] x)", ":multiple-of is a constraint on Integer, and String is not one")]
    [InlineData("(defn f [(x :type (Integer :multiple-of \"2\"))] x)", ":multiple-of takes a value of type Integer for n, but was given \"2\"")]
    [InlineData("(defn f [(x :type (Integer :multiple-of))] x)", ":multiple-of takes 1 value")]
    [InlineData("(defconstraint min :on Integer [] :check even?)", "defconstraint: min is a built-in constraint")]
    [InlineData("(defconstraint c :on Integer [])", "defconstraint: c needs :check")]
    [InlineData("(defconstraint c :on Integer [] :check even?)", "defconstraint: c needs :error")]
    [InlineData("(defconstraint c :on Integer [] :check 1 :error (fn [v] \"no\"))", "defconstraint: the :check of c must be a function")]
    public void What_cannot_be_is_said(string code, string message) =>
        Assert.Equal(message, Fails(Multiple + code));

    [Fact]
    public void A_constraint_is_exported_and_required_like_any_name()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(directory, "v.lsp"), "(module v (export multiple-of))\n" + Multiple);
        using var evaluator = new Evaluator();

        var result = evaluator.EvalAll(
            $"(require \"{directory}/v.lsp\" :as v) (defn f [(x :type (Integer :v/multiple-of 2))] x) (f 4)");

        Assert.Equal("4", result.ToSyntax());
    }

    [Theory]
    [InlineData("(deftype Side (one-of :l :r))", "(defn f [(x :type (Side :|))] x)")]
    [InlineData("(deftype Side (one-of :l :r))", "(defn f [(x :type (Side :|")]
    public void A_constraint_on_a_named_type_is_completed_after_the_name(string named, string source)
    {
        using var evaluator = new Evaluator();
        var before = Multiple + named + "\n(defconstraint left :on Side [] :check (fn [v] true) :error (fn [v & more] \"is refused\"))\n";
        var text = before + source.Replace("|", "");

        var completed = new Completer(evaluator).Complete(text, before.Length + source.IndexOf('|') switch { < 0 => source.Length, var at => at });

        Assert.Contains(":left", completed.Items);
    }

    [Theory]
    [InlineData("(Integer :max 10)")]
    [InlineData("(where Integer even? \"even\")")]
    public void Only_constraints_that_are_taken_are_offered_after_a_narrowed_named_type(string stands)
    {
        using var evaluator = new Evaluator();
        var text = Multiple + $"(deftype Small {stands})\n(defn f [(x :type (Small :";

        var found = new Completer(evaluator).Complete(text, text.Length);

        Assert.Equal([":multiple-of"], found.Items);
    }

    [Fact]
    public void A_constraint_on_a_named_type_follows_a_new_definition_of_it()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(deftype Id Integer)\n(defconstraint short :on Id [] :check (fn [v] true) :error (fn [v & more] \"is refused\"))");
        evaluator.EvalAll("(deftype Id String)");

        evaluator.EvalAll("(defn f [(x :type (Id :short))] x)");

        Assert.Equal("\"a\"", evaluator.EvalAll("(f \"a\")").ToSyntax());
    }

    [Fact]
    public void A_constraint_redefined_on_itself_is_still_read()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defconstraint a :on Integer [] :check (fn [v] true) :error (fn [v & more] \"is refused\"))");
        evaluator.EvalAll("(defconstraint a :on (Integer :a) [] :check (fn [v] true) :error (fn [v & more] \"is refused\"))");

        var refused = Assert.Throws<EvalException>(() => evaluator.EvalAll("(defn f [(x :type (Integer :a))] x)"));

        Assert.Contains("and Integer is not one", refused.Message);
    }

    [Theory]
    [InlineData("(defn f [(x :type (Integer :|))] x)")]
    [InlineData("(defn f [(x :type (Integer :|")]
    public void A_constraint_is_completed_with_the_code_closed_and_open(string source)
    {
        using var evaluator = new Evaluator();
        var text = Multiple + source.Replace("|", "");

        var found = new Completer(evaluator).Complete(text, Multiple.Length + source.IndexOf('|'));

        Assert.Equal([":max", ":min", ":multiple-of"], found.Items);
    }

    [Theory]
    [InlineData("(defn f [(x :type (Integer :multiple-of |))] x)")]
    [InlineData("(defn f [(x :type (Integer :multiple-of |")]
    public void The_values_of_a_constraint_are_shown_with_the_code_closed_and_open(string source)
    {
        using var evaluator = new Evaluator();
        var text = Multiple + source.Replace("|", "");

        var line = new SignatureHelper(evaluator).At(text, Multiple.Length + source.IndexOf('|'));

        Assert.Equal("(:multiple-of (n :type Integer))", line?.Label);
    }

    [Fact]
    public void A_constraint_is_described()
    {
        using var evaluator = new Evaluator();
        var text = Multiple + "(defn f [(x :type (Integer :multiple-of 2))] x)";

        var help = new Completer(evaluator).Help(":multiple-of", text, text.LastIndexOf(":multiple-of", StringComparison.Ordinal) + 3);

        Assert.Equal(("(:multiple-of (n :type Integer))", "A multiple."), (help?.Signature, help?.Doc));
    }

    private static List<string> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Select(f => f.Message)
    ];

    [Theory]
    [InlineData("(defn f [(x :type (Integer :multiple-of 2))] x)\n(f 4)")]
    [InlineData("(deftype Size Integer)\n(defconstraint c :on Size [(n :type Size)] :check (fn [v n] true) :error (fn [v & more] \"is refused\"))\n(defn f [(x :type (Integer :c 6))] x)\n(f 1)")]
    [InlineData("(defn g [&key type] type)\n(g :type (List :a :b))")]
    [InlineData("(deftype Age Integer)\n(defn f [(x :type (Age :min 3))] x)\n(f 4)")]
    public void The_editor_takes_a_value_that_fits_and_counts_a_use(string source) => Assert.Empty(Found(Multiple + source));

    [Theory]
    [InlineData("(defn f [(x :type (String :multiple-of 2))] x)\n(f \"a\")", "this does not suit the type")]
    [InlineData("(defn f [(x :type (Integer :multiple-of \"2\"))] x)\n(f 1)", "this is not a value of type Integer for n")]
    [InlineData("(defrecord R [(a :type (String :multiple-of 2))])", "this does not suit the type")]
    [InlineData("(defn f [x] :returns (Integer :multiple-off 2) x)\n(f 1)", "this is not a type")]
    public void The_editor_reports_a_constraint_that_is_used_wrongly(string source, string message) =>
        Assert.Contains(Found(Multiple + source), m => m.Contains(message, StringComparison.Ordinal));
}
