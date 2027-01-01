namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public sealed class PrivateTypeTests
{
    // An evaluator whose own code has a private type, and a function that takes one.
    private static Evaluator WithPrivateShape() => new([.. Core.Definitions, .. Parser.ParseAll("""
        (deftype %Box {:value Integer})
        (defn unbox [(box :type %Box)] (get box :value))
        """)]);

    [Fact]
    public void The_languages_private_type_is_checked_and_shown_as_what_it_stands_for()
    {
        using var evaluator = WithPrivateShape();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(unbox {:value \"a\"})"));

        Assert.DoesNotContain("%Box", DiagnosticRenderer.Render(error));
        Assert.Contains("Integer", DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("(defn f [(box :type %Box)] box)")]
    [InlineData("(require \"MODULE\")")]
    public void A_program_cannot_name_the_languages_private_type(string source)
    {
        using var folder = new ScriptFolder();
        folder.Write("m.lsp", "(module m)\n(defn f [(box :type %Box)] box)");
        using var evaluator = WithPrivateShape();

        var error = Assert.Throws<EvalException>(() =>
            evaluator.EvalAll(source.Replace("MODULE", folder.Path.Replace('\\', '/') + "/m.lsp")));

        Assert.Contains("unknown type %Box", error.Message);
    }

    [Fact]
    public void A_program_may_have_a_private_type_of_the_same_name()
    {
        using var evaluator = WithPrivateShape();

        var result = evaluator.EvalAll("(deftype %Box String) (defn f [(box :type %Box)] box) (str (f \"a\") (unbox {:value 1}))");

        Assert.Equal("\"a1\"", result.ToSyntax());
    }

    [Fact]
    public void Check_lets_a_file_that_needs_others_name_their_private_types()
    {
        var findings = Lispish.LanguageServer.Server.ForCheck(WithPrivateShape)
            .CheckText("file:///check.lsp", "(needs flow)\n(defn f [(box :type %Box)] (unbox box))");

        Assert.DoesNotContain(findings, f => f.Code == "unknown-type");
    }
}
