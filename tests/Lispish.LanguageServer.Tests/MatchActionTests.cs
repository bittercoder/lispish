namespace Lispish.LanguageServer.Tests;

public class MatchActionTests
{
    private const string Shapes = "(defunion Shape (circle (r :type Double)) (sq (side :type Double)))\n";

    private static string? Written(string code, int character)
    {
        var line = code.Split('\n').Length - 1;
        return Refactorings.At(code, line, character).Titled("Write a match") is { } action
            ? Refactorings.Apply(code, action)
            : null;
    }

    [Fact]
    public void EachCaseOfAUnionGetsAClause() =>
        Assert.Equal(Shapes + "(defn f [(s :type Shape)]\n  (match s\n    (circle r) nil\n    (sq side) nil))",
            Written(Shapes + "(defn f [(s :type Shape)]\n  s)", 2));

    [Fact]
    public void EachValueOfASetGetsAClause() =>
        Assert.Equal("(defn f [(c :type (one-of :a :b))]\n  (match c\n    :a nil\n    :b nil))",
            Written("(defn f [(c :type (one-of :a :b))]\n  c)", 2));

    [Fact]
    public void NilIsACaseOfItsOwn() =>
        Assert.Contains("nil nil", Written(Shapes + "(defn f [(s :type (or Shape nil))]\n  s)", 2));

    [Fact]
    public void EachRecordOfAUnionGetsAClause() =>
        Assert.Contains("(A x) nil\n    (B y) nil",
            Written("(defrecord A [x])\n(defrecord B [y])\n(defn f [(v :type (or A B))]\n  v)", 2));

    [Fact]
    public void EveryCaseIsAskedForThoughTheValueIsOne() =>
        Assert.Contains("(sq side) nil", Written(Shapes + "(def s (circle 1.0))\ns", 2));

    [Theory]
    [InlineData("(defn f [(n :type Integer)]\n  n)", 2)]
    [InlineData("(defn f [x]\n  x)", 2)]
    [InlineData("(defn f [(c :type (one-of :a :b))]\n  (match c :else 1))", 9)] // matched already
    [InlineData("(defn f [(c :type (one-of :a :b))] c)", 10)]                   // where it is bound
    [InlineData("(defn f [(c :type (one-of :a :b))] (set! c :a))", 39)]         // assigned
    public void NothingIsOffered(string code, int character) => Assert.Null(Written(code, character));
}
