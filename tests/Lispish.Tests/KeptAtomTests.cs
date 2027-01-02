using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>An atom keeps the type it was first declared with, and checks each write.</summary>
public sealed class KeptAtomTests
{
    private const string Functions = """
        (defn ints [(a :type (Atom Integer))] :returns Any a)
        (defn numbers [(a :type (Atom Number))] :returns Any a)
        (defn any [(a :type (Atom Any))] :returns Any a)
        (defn plain [(a :type Atom) (x :type Any)] :returns Any (reset! a x))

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
    [InlineData("(def a (atom 1))\n(ints a)\n(plain a \"x\")", "reset!")]
    [InlineData("(def a (atom 1))\n(ints a)\n(reset! a \"x\")", "reset!")]
    [InlineData("(def a (atom 1))\n(ints a)\n(swap! a str)", "swap!")]
    [InlineData("(def a (atom 1))\n(ints a)\n(compare-and-set! a 1 \"x\")", "compare-and-set!")]
    [InlineData("(def a (atom 1))\n(ints a)\n(numbers a)", "(Atom Integer)")]
    [InlineData("(def a (atom 1))\n(numbers a)\n(ints a)", "(Atom Number)")]
    [InlineData("(def (a :type (Atom Integer)) (atom 1))\n(reset! a \"x\")", "reset!")]
    [InlineData("(def a (atom 1))\n(ints (first [a]))\n(reset! a \"x\")", "reset!")]
    [InlineData("(defn f [(all :type (Vector (Atom Integer)))] :returns nil nil)\n(def a (atom 1))\n(f [a])\n(reset! a \"x\")", "reset!")]
    [InlineData("(defrecord holder [(held :type (Atom Integer))])\n(def a (atom 1))\n(holder a)\n(reset! a \"x\")", "reset!")]
    [InlineData("(def a (atom 1))\n(expect (Atom Integer) a)\n(reset! a \"x\")", "reset!")]
    [InlineData("(defn f [(x :type (Atom Integer)) (y :type (Atom Number))] :returns nil nil)\n(def a (atom 1))\n(f a a)", "(Atom Integer)")]
    public void What_an_atom_does_not_hold_is_refused(string source, string said) => Assert.Contains(said, Fails(source));

    [Theory]
    [InlineData("(def a (atom 1))\n(ints a)\n(reset! a 2)\n(swap! a inc)", "3")]
    [InlineData("(def a (atom 1))\n(ints a)\n(ints a)\n(any a)\n(plain a 5)", "5")]
    [InlineData("(def a (atom 1))\n(any a)\n(reset! a \"x\")", "\"x\"")]
    [InlineData("(def a (atom 1))\n(plain a \"x\")", "\"x\"")]
    [InlineData("(def a (atom 1))\n(matches? (Atom Integer) a)\n(reset! a \"x\")", "\"x\"")]
    [InlineData("(def a (atom 1))\n(if (matches? (Atom Integer) a) 1 2)\n(reset! a \"x\")", "\"x\"")]
    [InlineData("(def a (atom 1))\n(ints a)\n(matches? (Atom Number) a)", "false")]
    [InlineData("(defn f<A> [(x :type (Atom A))] :returns nil nil)\n(def a (atom 1))\n(f a)\n(reset! a \"x\")", "\"x\"")]
    [InlineData("(defenum Color :red :green)\n(defn f [(a :type (Atom Color))] :returns nil (reset! a :red) nil)\n(def a (atom Color:Green))\n(f a)\n(type-of @a)", "Color")]
    public void What_an_atom_holds_can_be_written(string source, string result) => Assert.Equal(result, Run(source));

    [Fact]
    public void Compare_and_set_takes_a_keyword_for_the_enum_value_that_is_held() => Assert.Equal("true", Run(
        "(defenum Color :red :green)\n(defn f [(a :type (Atom Color))] :returns nil (reset! a :red) nil)\n(def a (atom Color:Green))\n(f a)\n(compare-and-set! a :red :green)"));

    [Fact]
    public void A_keyword_that_an_atom_holds_becomes_the_enum_value_when_the_type_is_claimed() => Assert.Equal("Color", Run(
        "(defenum Color :red :green)\n(defn f [(a :type (Atom Color))] :returns nil nil)\n(def a (atom :red))\n(f a)\n(type-of @a)"));

    [Fact]
    public void A_host_cannot_write_what_the_atom_does_not_hold()
    {
        using var evaluator = new Evaluator();
        var atom = (AtomCell)evaluator.EvalAll(Functions + "(def a (atom 1))\n(ints a)\na");
        Assert.Throws<InvalidOperationException>(() => atom.Set(new StringValue("x")));
        Assert.Throws<InvalidOperationException>(() => atom.CompareAndSet(atom.Value, new StringValue("x")));
        atom.Set(new IntValue(2));
        Assert.Equal("#<atom 2>", atom.ToSyntax());
    }

    [Fact]
    public void A_write_that_is_refused_leaves_the_value() =>
        Assert.Equal("1", Run("(def a (atom 1))\n(ints a)\n(try (reset! a \"x\") (catch System.Exception _ nil))\n@a"));

    [Fact]
    public void A_write_through_a_plain_atom_is_clean_in_strict_mode() =>
        Assert.DoesNotContain(Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Functions + "(defn f [(a :type (Atom Integer))] :returns Any (plain a \"x\"))"),
            f => f.Severity == 1);
}
