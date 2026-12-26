using Lispish.Extension.Tests;

namespace Lispish.Tests;

/// <summary>What the tools make of what an extension adds, going by the evaluator that has it.</summary>
public class ExtensionToolingTests
{
    private static Evaluator With()
    {
        var evaluator = new Evaluator();
        evaluator.Use(new Greetings());
        return evaluator;
    }

    private static Completions Complete(string marked)
    {
        using var evaluator = With();
        var cursor = marked.IndexOf('|');
        return new Completer(evaluator).Complete(marked.Remove(cursor, 1), cursor);
    }

    [Theory]
    [InlineData("(gree|", "greet")]
    [InlineData("(gree|", "greet-later")]
    [InlineData("(gree|", "greet-all")]
    [InlineData("(greeting|", "greeting-of")]
    [InlineData("(def-tw|", "def-twice")]
    [InlineData("(def-twice width 1)\n(print wid|", "width")]
    public void CompletionOffersWhatItAdds(string marked, string offered) =>
        Assert.Contains(offered, Complete(marked).Items);

    [Theory]
    [InlineData("(greet \"a\")\n(def-twice width 1)\n(print width)", 0, "")]
    [InlineData("(def-twice width)", 1, "def-twice")]
    public void CheckKnowsItsForms(string source, int status, string reported)
    {
        using var folder = new ScriptFolder();
        var path = folder.Write("main.lsp", source);
        var (output, errors) = (new StringWriter(), new StringWriter());

        Assert.Equal(status, Check.Run(path, output, errors, make: With));

        Assert.Contains(reported, errors.ToString());
    }

    [Fact]
    public void SignatureHelpShowsAFunctionsSignature()
    {
        using var evaluator = With();

        var line = new SignatureHelper(evaluator).At("(greet ", 7);

        Assert.Equal("(greet name [greeting])", line?.Label);
    }
}
