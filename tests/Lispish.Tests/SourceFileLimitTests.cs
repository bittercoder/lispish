namespace Lispish.Tests;

/// <summary>Every file and version of a file that is read takes a number, which its positions keep.</summary>
public class SourceFileLimitTests
{
    [Fact]
    public void APositionStillHasItsFileAfterThousandsOfOthers()
    {
        for (var i = 0; i < 2000; i++) SourcePosition.Intern($"/no-such-folder/{i}.lsp", "");
        var file = SourcePosition.Intern("/no-such-folder/last.lsp", "(f)");

        var at = SourcePosition.At(1, 1, file, 0);

        Assert.Equal("/no-such-folder/last.lsp", at.File);
        Assert.True(at.IsKnown);
    }
}
