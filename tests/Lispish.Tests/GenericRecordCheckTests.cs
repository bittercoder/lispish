using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of a generic union with one case, named as the union is: a record with type parameters.</summary>
[LooseByDefault]
public sealed class GenericRecordCheckTests
{
    private const string Cell = "(defunion cell<A> (cell (value :type A)))\n(defn text [(x :type String)] :returns String x)\n";

    private static List<Finding> Found(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Cell + source).Where(f => f.Severity <= 2)];

    [Theory]
    [InlineData("(defn ints [(c :type (cell Integer))] c)\n(ints (cell \"a\"))")]
    [InlineData("(defn f [(c :type (cell Integer))] (text (:value c)))")]
    [InlineData("(defn f [(c :type (cell Integer))] (match c (cell v) (text v)))")]
    [InlineData("(defrecord holder [(c :type (cell Integer))])\n(holder (cell \"a\"))")]
    [InlineData("(deftype IntCell (cell Integer))\n(defn ints [(c :type IntCell)] c)\n(ints (cell \"a\"))")]
    public void What_the_record_holds_is_checked(string source) => Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn ints [(c :type (cell Integer))] c)\n(ints (cell 1))")]
    [InlineData("(defn f [(c :type (cell String))] (text (:value c)))")]
    [InlineData("(defunion pair<A> (left (v :type A)) (right (v :type A)))\n(defn f [(p :type (pair Integer))] p)")]
    [InlineData("(defn f [(c :type cell)] (with c :value 1))")]
    public void What_fits_is_not_reported(string source) => Assert.Empty(Found(source));

    [Fact]
    public void The_bare_name_is_still_a_record() =>
        Assert.Single(Found("(defn f [(c :type cell)] (with c :nope 1))"));
}
