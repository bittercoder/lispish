using Lispish;

namespace Lispish.Tests;

public class ReaderSwitchTests
{
    private const string Require = "(require lispish.common-lisp)\n";

    private static SExprBase Last(string text) => Parser.ParseAll(text)[^1];

    [Theory]
    [InlineData("~x")]
    [InlineData("@x")]
    [InlineData("~@x")]
    public void AfterRequiringCommonLispATildeAndAnAtSignArePartOfNames(string name) =>
        Assert.Equal(new Symbol(name), Last(Require + name));

    [Theory]
    [InlineData(",x", "(unquote x)")]
    [InlineData(",@x", "(unquote-splicing x)")]
    [InlineData(@"#\a", @"#\a")]
    [InlineData(@"\a", @"#\a")]
    [InlineData("#(a b)", "#(a b)")]
    [InlineData("[a b]", "#(a b)")]
    public void TheCommonLispReaderKeepsTheRest(string written, string read) =>
        Assert.Equal(Readers.CommonLisp.ReadOne(read), Last(Require + written));

    [Fact]
    public void WhatIsBeforeTheRequireIsReadAsLispish() =>
        Assert.Equal(Parser.Parse("(deref x)"), Parser.ParseAll("@x\n" + Require)[0]);

    [Theory]
    [InlineData("(if true (require lispish.common-lisp))")]
    [InlineData("'(require lispish.common-lisp)")]
    [InlineData("(require \"lispish.common-lisp\")")]
    [InlineData("(require lispish.frames)")]
    public void OnlyATopLevelRequireOfTheModuleByNameSwitches(string before) =>
        Assert.Equal(Parser.Parse("(deref x)"), Last(before + "\n@x"));

    [Fact]
    public void WhereAnExpressionEndsIsAsTheReaderThereSays()
    {
        var text = Require + "(f @(g))";
        var at = text.IndexOf('@');

        Assert.Equal(at + 1, Parser.EndOfExpression(text, at));
    }

    [Fact]
    public void AHostsEvaluationDoesNotChangeHowTheNextOneIsRead()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(require lispish.common-lisp)");

        Assert.Equal("1", evaluator.EvalAll("(def x (atom 1)) @x").ToSyntax());
    }

    [Fact]
    public void TheReplKeepsTheReaderForLaterEntries()
    {
        var output = new StringWriter();

        Repl.Run(new StringReader("(require lispish.common-lisp :refer (defvar))\n(defvar @count 3)\n(+ @count 1)\n"), output);

        Assert.Contains("4", output.ToString());
        Assert.DoesNotContain("error", output.ToString());
    }

    [Fact]
    public void AnotherReplStartsAsLispish()
    {
        var output = new StringWriter();

        Repl.Run(new StringReader("(def a (atom 7))\n@a\n"), output);

        Assert.Contains("7", output.ToString());
    }
}
