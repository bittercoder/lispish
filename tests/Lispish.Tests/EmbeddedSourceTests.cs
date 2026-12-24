namespace Lispish.Tests;

public class EmbeddedSourceTests
{
    private static SExprBase FirstForm(string file) => Core.Files.First(f => f.Name == file).Forms[0];

    [Fact]
    public void CoreFormsKnowWhichEmbeddedFileTheyAreFrom()
    {
        var at = FirstForm("sequences").Position;
        Assert.True(at.HasLocation);
        Assert.Equal("lispish-embedded:/core/sequences.lsp", at.SourceId);
        Assert.Null(at.File);
        Assert.True(at.Line >= 1);
    }

    [Fact]
    public void ThatLocationIsStillUnknownToErrors() =>
        Assert.False(FirstForm("sequences").Position.IsKnown);

    [Fact]
    public void ThePlaceTheTextIsKeptCanBeReadBack()
    {
        var text = EmbeddedSources.Read("lispish-embedded:/core/sequences.lsp");
        Assert.NotNull(text);
        Assert.Contains("(", text);
        Assert.Null(EmbeddedSources.Read("lispish-embedded:/core/nonesuch.lsp"));
    }

    [Fact]
    public void ALibraryIsNamedTheSameWay() =>
        Assert.Equal("lispish-embedded:/lib/common-lisp.lsp",
            EmbeddedSources.IdOf(Libraries.PathOf("lispish.common-lisp")!));

    [Fact]
    public void AnErrorInCoreIsStillShownAtTheCall()
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => own.Eval(Parser.Parse("(first 1 2 3)")));
        Assert.True(!error.Position.HasLocation || error.Position.IsKnown);
    }
}
