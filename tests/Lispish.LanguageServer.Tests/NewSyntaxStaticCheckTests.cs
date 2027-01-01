namespace Lispish.LanguageServer.Tests;

/// <summary>The static checks treat def, defn, fn and binding vectors as they treat the forms they stand beside.</summary>
[LooseByDefault]
public class NewSyntaxStaticCheckTests
{
    private static string[] Codes(string text) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///main.lsp", text)
            .Where(f => f.Severity <= 2).Select(f => f.Code!)];

    [Theory]
    [InlineData("(defn f [] (fstr (await 1)))")]
    [InlineData("(defn f [] (await 1))")]
    [InlineData("(def f (fn [] (await 1)))")]
    [InlineData("(defn-async f [] (map (fn [x] (await x)) [1]))")]
    [InlineData("(defn-async f [] (map (fn [x] (<! x)) [1]))")]
    [InlineData("(defn f [xs] (map (fn [x] (let [y] y)) xs))")]
    [InlineData("(defn f \"Doc.\" [] (if))")]
    [InlineData("(def 1 2)")]
    [InlineData("(defn f a)")]
    [InlineData("(fn x x)")]
    public void WhatFailsWheneverItRunsIsReported(string source) => Assert.Equal(["bad-form"], Codes(source));

    [Theory]
    [InlineData("(defn-async f [] (await (delay-async 1)))")]
    [InlineData("(def f (fn-async [] (await (delay-async 1))))")]
    [InlineData("(defn f [types] (types))")]
    [InlineData("(let [types (fn [] 1)] (types))")]
    [InlineData("(defn f [] (types))\n(defn types [] 1)")]
    [InlineData("`(def 1 ~(+ 1 2))")]
    [InlineData("(def f (fn [first count] (list first count)))")]
    [InlineData("(def f (fn-async [first count] (list first count)))")]
    [InlineData("(defn f [first count] (list first count))")]
    [InlineData("(defn f \"Doc.\" [first count] (list first count))")]
    [InlineData("(defn-async f [first count] (list first count))")]
    public void NothingIsSaidOfWhatIsSound(string source) => Assert.DoesNotContain("bad-form", Codes(source));

    [Theory]
    [InlineData("(defn-async work [] 1)\n(defn-async f [] (work) 2)")]
    [InlineData("(defn-async work [] 1)\n(def f (fn-async [] (work) 2))")]
    public void ATaskThatNothingAwaitsIsReported(string source) => Assert.Contains("unawaited-task", Codes(source));

    [Theory]
    [InlineData("(defn old [x] x)")]
    [InlineData("(def old (fn [x] x))")]
    public void ADefinitionOfAnotherFileIsCounted(string definition)
    {
        using var ws = new TempWorkspace([("lib.lsp", definition)]);
        var server = Server.ForCheck(() => new Evaluator());
        server.Folder(ws.Path);

        var found = server.CheckText(ws.UriOf("main.lsp"), "(require \"lib.lsp\")\n(old 1 2)");

        Assert.Equal(["wrong-arity"], found.Select(f => f.Code));
    }
}
