namespace Lispish.LanguageServer.Tests;

public class SquareVectorRenameTests
{
    [Theory]
    [InlineData("(define ^x 1)\n(println [x {:a x} @x])", "(define y 1)\n(println [y {:a y} @y])")]
    [InlineData("(define (f ^x) #{x})", "(define (f y) #{y})")]
    public void ANameInACollectionLiteralIsRenamedWithTheRest(string marked, string renamed) =>
        Assert.Equal(renamed, RenameTests.Renamed(marked, "y"));
}
