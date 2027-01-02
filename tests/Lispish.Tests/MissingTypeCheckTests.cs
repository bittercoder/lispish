using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>check reports new of a name that no type has.</summary>
public sealed class MissingTypeCheckTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", "(language :types :loose)\n" + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(new Nope)")]
    [InlineData("(defn f [] (new Nope 1))")]
    [InlineData("(new StringBuilder)")]
    public void A_name_that_no_type_has_is_reported(string source)
    {
        Assert.Equal("unknown-type", Assert.Single(Found(source)).Code);
        using var evaluator = new Evaluator();
        Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(source + "\n(f)"));
    }

    [Theory]
    [InlineData("(new DateTime 1)")]
    [InlineData("(import System.Text.StringBuilder)\n(new StringBuilder)")]
    [InlineData("(import System.Text.StringBuilder :as Builder)\n(new Builder)")]
    [InlineData("(import (System.Text StringBuilder))\n(new StringBuilder)")]
    [InlineData("(defclass Counter)\n(new Counter)")]
    [InlineData("(defn f [Kind] (new Kind))")]
    [InlineData("(defmacro make [name] `(defclass ~name))\n(make Widget)\n(new Widget)")]
    public void A_type_that_there_is_is_not(string source) => Assert.Empty(Found(source));
}
