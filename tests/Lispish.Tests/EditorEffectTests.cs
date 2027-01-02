using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What an editor makes of effects: the checks that it runs, and what it warns of in <c>dosync</c>.</summary>
public sealed class EditorEffectTests
{
    private static IReadOnlyList<string> Found(string text)
    {
        using var evaluator = new Evaluator();
        var server = Server.ForCheck(() => evaluator);
        return [.. server.CheckText("file:///a.lsp", text).Select(f => f.Whole is { } whole ? f.Message + "\n" + DiagnosticRenderer.Render(whole) : f.Message)];
    }

    private static string Constraint(string check, string before = "") =>
        before + "(defconstraint ok :on Integer [] :check " + check + " :error (fn [v] \"has to be ok\"))\n"
        + "(defn f [(x :type (Integer :ok))] x)\n(f 3)";

    [Theory]
    [InlineData("(fn [v] (even? v))")]
    [InlineData("even?")]
    [InlineData("(fn [v] (two v))")]
    [InlineData("(fn [v] (every? two (list v)))")]
    public void A_pure_check_is_run_on_a_literal(string check) =>
        Assert.Contains(Found(Constraint(check, "(defn two [v] (= 0 (mod v 2)))\n")), m => m.Contains("has to be ok"));

    [Theory]
    [InlineData("(fn [v] (println v) false)")]
    [InlineData("(fn [v] (System.IO.File:Exists \"x\"))")]
    [InlineData("(fn [v] (bad v))")]
    [InlineData("(fn [v] (nothing v))")]
    [InlineData("(make)")]
    [InlineData("(fn [v] (every? println (list v)))")]
    [InlineData("(fn [v] (every? v (list v)))")]
    public void A_check_that_is_not_proven_pure_is_not_run(string check) =>
        Assert.DoesNotContain(Found(Constraint(check, "(defn bad [v] (println v) false)\n")), m => m.Contains("has to be"));

    [Theory]
    [InlineData("(fn [v] (loop [] (recur)))")]
    [InlineData("(fn [v] (loop [s \"xxxxxxxx\"] (recur (str s s))))")]
    public void A_check_that_does_not_end_is_given_up(string check) =>
        Assert.DoesNotContain(Found(Constraint(check)), m => m.Contains("has to be"));

    [Theory]
    [InlineData("(def t (tref 0))\n(dosync (println 1) (swap! t inc))", "println")]
    [InlineData("(def t (tref 0))\n(await (dosync-async (println 1) (swap! t inc)))", "println")]
    [InlineData("(def t (tref 0))\n(defn loud [x] (println x) x)\n(dosync (swap! t loud))", "loud, which calls println")]
    [InlineData("(def a (atom 0))\n(dosync (swap! a inc))", "swap!")]
    [InlineData("(defn log [x] (println x))\n(dosync (log 1))", "log, which calls println")]
    public void An_effect_that_a_retry_repeats_is_warned_of(string text, string said) =>
        Assert.Contains(Found(text), m => m.Contains($"dosync: {said}"));

    [Theory]
    [InlineData("(def t (tref 0))\n(dosync (swap! t inc) @t)")]
    [InlineData("(def t (tref 0))\n(dosync (after-commit (println @t)))")]
    [InlineData("(defn f [r] (dosync (swap! r inc)))")]
    [InlineData("(dosync (System.Console:WriteLine 1))")]
    public void What_is_not_known_to_repeat_is_not_warned_of(string text) =>
        Assert.DoesNotContain(Found(text), m => m.Contains("dosync:"));

    [Fact]
    public void A_broken_declaration_of_purity_is_shown() =>
        Assert.Contains(Found("(defn f [x] (declare pure) (println x))"), m => m.Contains("f: declared pure, but calls println"));

    [Theory]
    [InlineData("(defn f [x] (declare pu|) x)")]
    [InlineData("(defn f [x] (declare pu|")]
    public void Pure_is_completed_with_the_code_closed_and_open(string source)
    {
        using var evaluator = new Evaluator();

        var found = new Completer(evaluator).Complete(source.Replace("|", ""), source.IndexOf('|'));

        Assert.Equal(["pure"], found.Items);
    }

    [Fact]
    public void Checking_a_form_at_the_repl_runs_only_a_pure_check()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("""
            (def ran (atom 0))
            (defconstraint loud :on Integer [] :check (fn [v] (swap! ran inc) false) :error (fn [v & more] "is refused"))
            (defconstraint ok :on Integer [] :check (fn [v] false) :error (fn [v] "has to be ok"))
            (defn f [(x :type (Integer :loud))] x)
            (defn g [(x :type (Integer :ok))] x)
            """);

        Assert.Equal("()", evaluator.EvalAll("(check (f 1))").ToSyntax());
        Assert.NotEqual("()", evaluator.EvalAll("(check (g 1))").ToSyntax());
        Assert.Equal("0", evaluator.EvalAll("@ran").ToSyntax());
    }

    [Fact]
    public void A_required_constraint_is_run_where_it_is_pure()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(directory, "v.lsp"),
            "(module v (export ok))\n(defn two [n] (even? n))\n"
            + "(defconstraint ok :on Integer [] :check (fn [n] (two n)) :error (fn [n] \"has to be ok\"))\n");
        var main = Path.Combine(directory, "a.lsp");
        File.WriteAllText(main, "(require \"v.lsp\" :as v)\n(defn f [(x :type (Integer :v/ok))] x)\n(f 3)");
        using var evaluator = new Evaluator();
        var server = Server.ForCheck(() => evaluator);
        server.Reach(main);

        Assert.Contains(server.Check(main).Findings, f => DiagnosticRenderer.Render(f.Whole!).Contains("has to be ok"));
    }

    [Theory]
    [InlineData("System.IO.File:Delete")]
    [InlineData("println")]
    public void Checking_a_form_runs_no_built_in_check_that_is_not_pure(string check)
    {
        var file = Path.GetTempFileName();
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"(defconstraint gone :on String [] :check {check} :error (fn [v] \"no\")) (defn f [(x :type (String :gone))] x)");

        evaluator.EvalAll($"(check (f \"{file.Replace("\\", "/")}\"))");

        Assert.True(File.Exists(file));
    }
}
