using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of a capitalised name that nothing defines.</summary>
public sealed class CheckCapitalisedNameTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("Nothingness")]
    [InlineData("(println Foo)")]
    [InlineData("(def x Foo)")]
    public void A_name_that_nothing_defines_is_reported(string source) =>
        Assert.Contains("is not defined", Assert.Single(Found(source)).Message);

    [Theory]
    [InlineData("(defrecord Cup [size])\n(println Cup)")]
    [InlineData("(println System.Math)\n(println String)")]
    [InlineData("(defunion Shape (Circle r) (Dot))\n(println Dot)")]
    [InlineData("(import System.Text)\n(println (typeof StringBuilder))")]
    public void A_name_that_something_defines_is_not_reported(string source) =>
        Assert.DoesNotContain(Found(source), f => f.Message.Contains("is not defined"));

    [Fact]
    public void A_type_of_a_module_that_is_only_required_is_unknown_to_typeof()
    {
        using var folder = new ScriptFolder();
        folder.Write("main.lsp", "(require \"boxes.lsp\")\n(typeof Box)\n");
        folder.Write("boxes.lsp", "(module boxes (export Box))\n(defrecord Box [v])\n");
        var errors = new StringWriter();
        Check.Run(Path.Combine(folder.Path, "main.lsp"), new StringWriter(), errors);
        Assert.Contains("no type is named Box", folder.Said(errors));
    }
}
