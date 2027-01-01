namespace Lispish.LanguageServer.Tests;

public class PatternAndCastCheckTests
{
    // Errors and warnings, as "code: message".
    private static string[] Found(string text) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///main.lsp", text)
            .Where(f => f.Severity <= 2).Select(f => $"{f.Code}: {f.Message}")];

    [Theory]
    [InlineData("(match 1 (:type Integer) 2 :else 3)", "bad-form")]
    [InlineData("(match 1 (Integer a b) 2 :else 3)", "bad-form")]
    [InlineData("(match 1 (\"a\" b) 2 :else 3)", "bad-form")]
    [InlineData("(match 1 (Strin s) 2 :else 3)", "unknown-type")]
    [InlineData("(match [1] [(Strin s)] 2 :else 3)", "unknown-type")]
    [InlineData("(match 1 (or (Strin s) (Integer s)) 2 :else 3)", "unknown-type")]
    [InlineData("(defmacro m [x] `(cast Intt ~x))\n(m 1)", "unknown-type")]
    [InlineData("(defmacro m [n] `(defn ~n [(a# :type Strin)] a#))\n(m f)", "unknown-type")]
    public void What_fails_when_run_is_reported(string source, string code)
    {
        Assert.Contains(Found(source), f => f.StartsWith(code + ":", StringComparison.Ordinal));
        using var evaluator = new Evaluator();
        Assert.ThrowsAny<Exception>(() => evaluator.EvalAll(source));
    }

    [Theory]
    [InlineData("(match 1 (Integer n) n :else 3)")]
    [InlineData("(match [1 2] [a (Integer b)] 2 (list a & more) 3 :else 5)")]
    [InlineData("(match {:a 1} (dict :a (? number? (Integer n))) n (app count (Integer c)) c :else 3)")]
    [InlineData("(match [1 2] (cons h t) h :else 3)")]
    [InlineData("(match 3 'a 1 :else 0)")]
    [InlineData("(def limit 3)\n(match 3 (== limit) 1 :else 0)")]
    [InlineData("(match 1 (number n) n (integer i) i :else 3)")]
    [InlineData("(defpattern twice [p] `(? even? ~p))\n(match 2 (twice n) n :else 3)")]
    [InlineData("(defrecord point [x y])\n(match (point 1 2) (point x y) x)")]
    [InlineData("(match \"a\" (String s :Length n) n :else 3)")]
    [InlineData("(println (cast String \"a\") (as Boolean true))")]
    [InlineData("(defmacro m [x] `(cast String ~x))\n(m \"a\")")]
    public void What_runs_is_not_reported(string source)
    {
        Assert.Empty(Found(source));
        using var evaluator = new Evaluator();
        evaluator.EvalAll(source);
    }
}
