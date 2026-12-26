namespace Lispish.LanguageServer.Tests;

/// <summary>What a hover says of a function of a built-in module.</summary>
public class BuiltInHoverTests
{
    private static (string Detail, string Markdown) Described(string text, string name)
    {
        var definitions = Definitions.Find(text, Evaluator.CoreForms);
        var module = new FileInfo("lispish:/m.lsp", text, false, "lispish.m", definitions, []);
        return Server.DescribeBuiltIn(module, definitions.Single(d => d.Name == name), name)!.Value;
    }

    [Theory]
    [InlineData("(define (f a &optional (b 2)) a)")]
    [InlineData("(defn f [a &optional (b 2)] a)")]
    [InlineData("(defn f [a &optional [b 2]] a)")]
    public void ADefaultIsShownAsAList(string text) =>
        Assert.Equal("(f a &optional (b 2))", Described(text, "f").Detail);

    [Fact]
    public void AMacrosGroupsAreShownAsVectors() =>
        Assert.Equal("(m [a b] & body)", Described("(defmacro m [(a b) & body] 1)", "m").Detail);

    [Theory]
    [InlineData("(defn f \"Before.\" [a] a)", "Before.")]
    [InlineData("(defn f [a] \"After.\" a)", "After.")]
    public void ADocStringIsShownWhereverItIsWritten(string text, string doc) =>
        Assert.EndsWith(doc, Described(text, "f").Markdown);
}
