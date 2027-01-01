using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What atoms, trefs and tasks are declared to hold.</summary>
public sealed class TypeCellTests
{
    private const string Wanted = """
        (language :types :strict)
        (defn text [(s :type String)] :returns String s)
        (defn whole [(n :type Integer)] :returns Integer n)

        """;

    private static List<string> Found(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Wanted + code)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    private static string Run(string code) => new Evaluator().EvalAll(code).ToSyntax();

    [Theory]
    [InlineData("(def (a :type (Atom Integer)) (atom 0)) (defn f [] :returns Integer (whole @a))")]
    [InlineData("(defn f [(r :type (TRef Integer))] :returns Integer (whole (deref r)))")]
    [InlineData("(defrecord box [(items :type (TRef String))]) (defn f [(b :type box)] :returns String (text @(:items b)))")]
    [InlineData("(defn f [(a :type (Atom Integer))] :returns Integer (whole (swap! a inc)))")]
    [InlineData("(defn f<A> [(a :type (Atom A))] :returns A @a) (defn g [(a :type (Atom Integer))] :returns Integer (whole (f a)))")]
    public void What_a_declared_cell_holds_is_known(string code) => Assert.Empty(Found(code));

    [Theory]
    [InlineData("(defn f [(a :type (Atom Integer))] :returns String (text @a))")]
    [InlineData("(defn f [(a :type (Atom Integer))] (reset! a \"x\"))")]
    [InlineData("(defn f [(r :type (TRef Integer))] (compare-and-set! r 0 \"x\"))")]
    [InlineData("(defn f [(a :type (Atom Integer))] (swap! a (fn [n] \"x\")))")]
    [InlineData("(def (a :type (Atom Integer)) (atom \"x\"))")]
    public void A_wrong_use_of_what_a_cell_holds_is_reported(string code) => Assert.NotEmpty(Found(code));

    [Theory]
    [InlineData("(matches? (Atom Integer) (atom 1))", "true")]
    [InlineData("(matches? (Atom Integer) (atom \"a\"))", "false")]
    [InlineData("(matches? (TRef Integer) (tref \"a\"))", "false")]
    [InlineData("(matches? (TRef Integer) (atom 1))", "false")]
    [InlineData("(let [a (atom 1) first (matches? (Atom Integer) a)] (reset! a \"x\") [first (matches? (Atom Integer) a)])", "[true false]")]
    public void A_cell_is_checked_for_what_it_holds_now(string code, string expected) => Assert.Equal(expected, Run(code));

    [Theory]
    [InlineData("(defn-async n [] 1) (defn f [] :returns (Task Integer) (n))")]
    [InlineData("(deftype S {:a Integer}) (defn-async n [] {:a 1}) (defn f [] :returns (Task S) (n))")]
    [InlineData("(require lispish.frames :as fr) (defn f [(c :type Chan)] :returns (Task Frame) (fr/from-chan c))")]
    [InlineData("(defn-async f [(t :type (Task Integer))] :returns Integer (whole (await t)))")]
    [InlineData("(defn-async f<A> [(t :type (Task A))] :returns A (await t)) (defn-async g [(t :type (Task Integer))] :returns Integer (whole (await (f t))))")]
    public void A_task_of_any_type_can_be_declared(string code) => Assert.DoesNotContain(Found(code), m => m.Contains("type") && !m.Contains("(await (f t))"));

    [Fact]
    public void A_wrong_use_of_what_a_task_gives_is_reported() =>
        Assert.NotEmpty(Found("(defn-async f [(t :type (Task Integer))] :returns String (text (await t)))"));

    [Fact]
    public void A_record_named_Task_is_still_a_type() =>
        Assert.Equal("1", Run("(defrecord Task [n]) (defn f [(t :type Task)] (:n t)) (f (Task 1))"));
}
