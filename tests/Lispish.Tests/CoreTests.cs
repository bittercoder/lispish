using Lispish;

namespace Lispish.Tests;

/// <summary>The definitions every program starts with, which are written in Lispish in core.lsp.</summary>
public class CoreTests
{
    private static string Eval(string source, int maxDepth = 10_000)
    {
        var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(when true 1 2)", "2")]
    [InlineData("(when false (undefined))", "nil")]
    [InlineData("(unless false 1 2)", "2")]
    [InlineData("(unless true (undefined))", "nil")]
    [InlineData("(-> 5)", "5")]
    [InlineData("(-> 5 (- 1) (list 2))", "(4 2)")]
    [InlineData("(-> '(1 2) rest first)", "2")]
    [InlineData("(-> \"abc\" .ToUpper (.Substring 1) .Length)", "2")]
    [InlineData("(->> 5 (- 1))", "-4")]
    [InlineData("(->> '(1 2 3) (map (lambda (n) (* n 10))) (take 2))", "(10 20)")]
    [InlineData("(->> '(1 2) rest)", "(2)")]
    [InlineData("(.ToString (doto (new System.Text.StringBuilder) (.Append \"a\") (.Append \"b\")))", "\"ab\"")]
    [InlineData("(doto 5 (+ 1))", "5")] // the steps are for their effect: the value itself comes back
    [InlineData("(let (s (new System.Text.StringBuilder)) (dotimes (i 3) (.Append s i)) (.ToString s))", "\"012\"")]
    [InlineData("(dotimes (i 3) i)", "nil")]
    [InlineData("(list? '(1))", "true")]
    [InlineData("(list? 1)", "false")]
    // a name used by the program does not upset a core macro
    [InlineData("(let (limit 2 loop 3 list 4) (dotimes (i limit) (+ i loop list)))", "nil")]
    public void Works(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void DotimesLoopsWithoutNesting() => Assert.Equal("nil", Eval("(dotimes (i 100000) i)", maxDepth: 2));

    [Fact]
    public void CoreIsEmbeddedInTheAssembly() =>
        Assert.Contains("Lispish.core.lsp", typeof(Evaluator).Assembly.GetManifestResourceNames());

    [Fact]
    public void TheyAreListedAsMacros() => Assert.Contains("#<macro unless>", Eval("(names :macro)"));
}

public class MacroHighlightingTests
{
    [Fact]
    public void AMacrosParametersAreNotHighlightedAsACall()
    {
        const string source = "(defmacro m (x y) (list x))";
        var styles = Highlighter.Classify(source);
        Assert.Equal(Style.Plain, styles[source.IndexOf("x y", StringComparison.Ordinal)]);
        Assert.Equal(Style.Head, styles[source.IndexOf("list", StringComparison.Ordinal)]);
    }
}
