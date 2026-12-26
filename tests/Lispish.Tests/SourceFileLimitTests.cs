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

        // Neither the line nor the column gives up anything for the file's number.
        var far = SourcePosition.At(1_000_000, 2_097_151, file, 0);
        Assert.Equal((1_000_000, 2_097_151), (far.Line, far.Column));
        Assert.Equal("/no-such-folder/last.lsp", far.File);
        var moved = far.Moved(3, 4);
        Assert.Equal((3, 4, "/no-such-folder/last.lsp"), (moved.Line, moved.Column, moved.File));
    }
}
