namespace Lispish.LanguageServer.Tests;

/// <summary>Code that is written inside something else is judged as code anywhere is.</summary>
[LooseByDefault]
public class ContainedCodeTests
{
    private static string[] Codes(string text) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///main.lsp", text)
            .Where(f => f.Severity <= 2).Select(f => f.Code!)];

    [Theory]
    [InlineData("(fstr \"a\" (if))")]
    [InlineData("($ [x (if)] \"{x}\")")]
    [InlineData("(fstr (:each [x (if)] x))")]
    [InlineData("(defn f [] (fstr (await 1)))")]
    [InlineData("(defn f [] ($ [x (await 1)] \"{x}\"))")]
    public void WhatTheArgumentsOfFstrAndInterpolationRunIsReported(string source) =>
        Assert.Equal(["bad-form"], Codes(source));

    [Theory]
    [InlineData("($ [types 1] \"{types}\")")]
    [InlineData("($ :culture System.Globalization.CultureInfo:InvariantCulture [new 1] \"{new}\")")]
    [InlineData("(fstr (:each [types (list 1 2)] types))")]
    public void TheirBindingsAreNotCalls(string source) => Assert.Empty(Codes(source));

    [Fact]
    public void AnFstrOfTheProgramsOwnIsNotLookedInto() =>
        Assert.Empty(Codes("(defmacro fstr [& parts] `(quote ~parts))\n(fstr (if))"));

    [Theory]
    [InlineData("(defn-async f [] (map (fn [x] (await x)) (list 1)))")]
    [InlineData("(defn-async f [] (map (fn [x] (<! x)) (list 1)))")]
    public void AnArrowFunctionCannotWait(string source) => Assert.Equal(["bad-form"], Codes(source));

    [Theory]
    [InlineData("(m old)")]
    [InlineData("(m(old 1))")]
    [InlineData("(m 1 (old 1))")]
    public void NothingIsSaidOfADeprecatedNameGivenToWhatCannotBeRead(string call) =>
        Assert.Equal(["module"], Codes("(require \"missing.lsp\")\n(defn old [x] x)\n(deprecate old :since \"1\")\n" + call));

    [Theory]
    [InlineData("(m(if))")]
    [InlineData("(defn g [a] a)\n(m(g 1 2))")]
    public void AnArgumentWrittenAgainstTheHeadIsLeftAlone(string call) =>
        Assert.Equal(["module"], Codes("(require \"missing.lsp\")\n" + call));
}
