using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>A tref keeps the type it was first declared with, and a transaction that does not commit gives none.</summary>
public sealed class KeptTRefTests
{
    private const string Functions = """
        (defn ints [(a :type (TRef Integer))] :returns Any a)
        (defn numbers [(a :type (TRef Number))] :returns Any a)
        (defn plain [(a :type TRef) (x :type Any)] :returns Any (dosync (reset! a x)))
        (defenum Color :red :green)
        (defn colour [(a :type (TRef Color))] :returns Any a)

        """;

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Functions + source).ToSyntax();
    }

    private static string Fails(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(Functions + source)).Message;
    }

    [Theory]
    [InlineData("(def a (tref 1))\n(ints a)\n(plain a \"x\")", "reset!: this tref holds Integer")]
    [InlineData("(def a (tref 1))\n(ints a)\n(dosync (swap! a str))", "swap!: this tref holds Integer")]
    [InlineData("(def a (tref 1))\n(ints a)\n(dosync (compare-and-set! a 1 \"x\"))", "compare-and-set!: this tref")]
    [InlineData("(def a (tref 1))\n(ints a)\n(dosync (commute! a str))", "commute!: this tref holds Integer")]
    [InlineData("(def a (tref 1))\n(dosync (commute! a str) (ints a))", "(TRef Integer)")]
    [InlineData("(def a (tref 1))\n(dosync (ints a) (plain a \"x\"))", "reset!: this tref holds Integer")]
    [InlineData("(def a (tref 1))\n(dosync (ints a) (numbers a))", "(TRef Integer)")]
    [InlineData("(def a (tref 1))\n(dosync (reset! a \"x\") (ints a))", "ints")]
    [InlineData("(def a (tref 1))\n(ints a)\n(numbers a)", "(TRef Integer)")]
    [InlineData("(def (a :type (TRef Integer)) (tref 1))\n(dosync (reset! a \"x\"))", "reset!")]
    [InlineData("(defrecord holder [(held :type (TRef Integer))])\n(def a (tref 1))\n(holder a)\n(plain a \"x\")", "reset!")]
    public void What_a_tref_does_not_hold_is_refused(string source, string said) => Assert.Contains(said, Fails(source));

    [Theory]
    [InlineData("(def a (tref 1))\n(ints a)\n(dosync (swap! a inc))\n(dosync (commute! a inc))\n@a", "3")]
    [InlineData("(def a (tref 1))\n(dosync (ints a) (swap! a inc))\n@a", "2")]
    [InlineData("(def a (tref 1))\n(matches? (TRef Integer) a)\n(plain a \"x\")", "\"x\"")]
    [InlineData("(def a (tref 1))\n(try (dosync (ints a) (raise-error \"no\")) (catch System.Exception _ nil))\n(plain a \"x\")", "\"x\"")]
    [InlineData("(def a (tref 1))\n(def b (tref true))\n(dosync (or-else (do (ints a) (when @b (retry))) nil))\n(plain a \"x\")", "\"x\"")]
    [InlineData("(def a (tref 1))\n(dosync (ints a))\n(matches? (TRef Number) a)", "false")]
    [InlineData("(def a (tref :red))\n(colour a)\n(type-of @a)", "Color")]
    [InlineData("(def a (tref :red))\n(dosync (colour a))\n(type-of @a)", "Color")]
    [InlineData("(def a (tref :red))\n(colour a)\n(dosync (compare-and-set! a :red :green))", "true")]
    public void What_a_tref_holds_can_be_written(string source, string result) => Assert.Equal(result, Run(source));

    [Fact]
    public void A_commit_that_only_gives_a_type_tells_no_watch() => Assert.Equal("0", Run(
        "(def seen (atom 0))\n(def a (tref 1))\n(add-watch a :w (fn [k r old new] (swap! seen inc)))\n(dosync (ints a))\n@seen"));

    [Fact]
    public async Task A_write_made_while_another_thread_gives_the_type_is_checked()
    {
        for (var round = 0; round < 50; round++)
        {
            using var evaluator = new Evaluator();
            var cell = (TRefCell)evaluator.EvalAll(Functions + "(def a (tref 1))\na");
            var writer = Task.Run(() =>
            {
                try { evaluator.EvalAll("(plain a \"x\")"); } catch (EvalException) { }
            }, TestContext.Current.CancellationToken);
            var claimed = true;
            try { evaluator.EvalAll("(ints a)"); } catch (EvalException) { claimed = false; }
            await writer;
            Assert.Equal(claimed, cell.Value is IntValue);
        }
    }

    [Fact]
    public void A_write_through_a_plain_tref_is_clean_in_strict_mode() =>
        Assert.DoesNotContain(Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Functions + "(defn f [(a :type (TRef Integer))] :returns Any (plain a \"x\"))"),
            f => f.Severity == 1);
}
