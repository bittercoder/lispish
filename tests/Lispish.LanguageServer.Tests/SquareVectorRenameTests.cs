namespace Lispish.LanguageServer.Tests;

public class SquareVectorRenameTests
{
    [Theory]
    [InlineData("(def ^x 1)\n(println [x {:a x} @x])", "(def y 1)\n(println [y {:a y} @y])")]
    [InlineData("(defn f [^x] #{x})", "(defn f [y] #{y})")]
    public void ANameInACollectionLiteralIsRenamedWithTheRest(string marked, string renamed) =>
        Assert.Equal(renamed, RenameTests.Renamed(marked, "y"));
}
