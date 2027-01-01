using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>A case that says which instance of its union it makes, with <c>:as</c>.</summary>
public class CaseResultTypeTests
{
    private const string Expr = """
        (defunion Expr<T>
          (lit (n :type Integer) :as (Expr Integer))
          (is-zero (e :type (Expr Integer)) :as (Expr Boolean))
          (when-else (c :type (Expr Boolean)) (a :type (Expr T)) (b :type (Expr T))))

        """;

    private const string Eval = """
        (defn ev<T> [(e :type (Expr T))] :returns T
          (match e (lit n) n (is-zero x) (= (ev x) 0) (when-else c a b) (if (ev c) (ev a) (ev b))))

        """;

    private static IReadOnlyList<Finding> Check(string code) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///case.lsp", code).Where(f => f.Severity <= 2)];

    [Fact]
    public void TheExpressionExampleRunsAndChecksWithNothingLeftUnknown()
    {
        const string code = "(language :types :strict)\n" + Expr + Eval + "(ev (when-else (is-zero (lit 0)) (lit 1) (lit 2)))";

        Assert.Empty(Check(code));
        using var evaluator = new Evaluator();
        Assert.Equal("1", evaluator.EvalAll(code).ToSyntax());
    }

    [Theory]
    [InlineData("(defn f [(e :type (Expr Integer))] 1) (f (is-zero (lit 1)))")]
    [InlineData("(when-else (lit 1) (lit 2) (lit 3))")]
    [InlineData("(is-zero (is-zero (lit 1)))")]
    public void AValueOfAnotherInstanceIsRefusedByRunAndCheck(string code)
    {
        Assert.NotEmpty(Check(Expr + code));
        using var evaluator = new Evaluator();
        Assert.Throws<EvalException>(() => evaluator.EvalAll(Expr + code));
    }

    [Theory]
    [InlineData("(defn f [(e :type (Expr Integer))] (match e (lit n) n (when-else c a b) 0))")]
    [InlineData("(defn f [(e :type (Expr Boolean))] (match e (is-zero x) 0 (when-else c a b) 0))")]
    [InlineData("(defn f [e] (match e (lit n) n (when-else c a b) 0))")]
    public void ACaseThatCannotBeIsNotAskedFor(string code)
    {
        Assert.Empty(Check(Expr + code));
        Assert.Empty(Check("(language :types :strict)\n" + Expr + code.Replace("[e]", "[(e :type (Expr Integer))]")));
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Expr + code);
    }

    [Fact]
    public void AClauseForACaseThatCannotBeIsSaid()
    {
        var found = Assert.Single(Check(
            Expr + "(defn f [(e :type (Expr Integer))] (match e (lit n) n (is-zero x) 0 (when-else c a b) 0))"));

        Assert.Equal("unreachable-clause", found.Code);
    }

    [Fact]
    public void ACaseThatCanBeIsStillAskedFor()
    {
        var found = Assert.Single(Check(Expr + "(defn f [(e :type (Expr Integer))] (match e (lit n) n))"));

        Assert.Contains("when-else", found.Message);
    }

    [Theory]
    [InlineData("(lit n) \"no\" (is-zero x) (= (ev x) 0) (when-else c a b) (ev a)", "Integer")]
    [InlineData("(lit n) n (is-zero x) 5 (when-else c a b) (ev a)", "Boolean")]
    public void InStrictModeABranchGivesWhatItsCaseSaysTheVariableIs(string clauses, string wanted)
    {
        var found = Assert.Single(Check($"(language :types :strict)\n{Expr}(defn ev<T> [(e :type (Expr T))] :returns T (match e {clauses}))"));

        Assert.Equal(wanted, found.Whole?.Expected);
    }

    [Theory]
    [InlineData("(defn f [(e :type (Expr Boolean))] (match e (lit n) n (when-else c a b) 1))", "is-zero")]
    [InlineData("(defn f<T> [(e :type (Expr T))] (match e (lit n) n (when-else c a b) 1))", "is-zero")]
    public void TheDeclaredTypeSaysWhatIsMissingWithoutStrict(string code, string missing)
    {
        Assert.Contains(Check(Expr + code), f => f.Code == "incomplete-match" && f.Message.Contains(missing));
    }

    [Fact]
    public void AFieldOfACaseThatSaysWhatItMakesIsOfWhatThatMakesTheParameter()
    {
        const string code = """
            (language :types :strict)
            (defunion E<T> (boxed (x :type T) :as (E (List T))))
            (defn f [(e :type (E (List Boolean)))] :returns Integer (match e (boxed true) 1 (boxed false) 2))
            """;

        Assert.Empty(Check(code));
    }

    [Fact]
    public void ACaseMayHaveMetadataAfterWhatItMakes()
    {
        using var evaluator = new Evaluator();

        evaluator.EvalAll("(defmeta tag [(name :type String)] :on #{:case}) (defunion E<T> (lit (n :type Integer) :as (E Integer) (:meta (tag \"a\")))) (lit 1)");
    }

    [Fact]
    public void ASignatureOfACaseStopsBeforeWhatItMakes()
    {
        var code = Expr + "(lit ";
        using var evaluator = new Evaluator();

        var line = new SignatureHelper(evaluator).At(code, code.Length);

        Assert.DoesNotContain(":as", line?.ToString());
    }

    [Fact]
    public void WhatACaseMakesIsStillSaidOnTheClass()
    {
        using var one = new Evaluator();
        var type = (Type)((DotNetObject)one.EvalAll(Expr + "(.BaseType (.GetType (lit 1)))")).Value!;
        using var other = new Evaluator();

        var read = other.DeclarationOf(type)!;

        Assert.Equal(one.DeclarationNamed("Expr")!.ToString(), read.ToString());
        Assert.Equal("(Expr Boolean)", read.Case("is-zero")!.As!.ToString());
    }
}
