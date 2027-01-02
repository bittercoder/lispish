using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>A definterface that cannot run fails a check.</summary>
public sealed class CheckInterfaceDefinitionTests
{
    private static List<Finding> Found(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)];

    [Theory]
    [InlineData("(definterface IThing (area))")]
    [InlineData("(definterface 5)")]
    public void A_malformed_definterface_is_an_error(string source) =>
        Assert.Equal(1, Assert.Single(Found(source)).Severity);

    [Fact]
    public void A_definterface_that_can_run_is_not_reported() =>
        Assert.Empty(Found("(definterface IThing (property Size int))"));
}
