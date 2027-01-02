using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>Where strict mode asks about a value whose declared type is broader than what is wanted.</summary>
public sealed class StrictBroaderTypeTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn whole [(n :type Integer)] :returns Integer n)
        (defn small [(n :type Int32)] :returns Integer 1)
        (defn real [(n :type Double)] :returns Integer 1)
        (defn text [(s :type String)] :returns Integer 1)
        (defn thing [(o :type Object)] :returns Integer 1)
        (defn listed [(l :type (List Integer))] :returns Integer 1)
        (defn items [(s :type (Seq Any))] :returns Integer 1)
        (defn named [(p :type {:name String})] :returns Integer 1)
        (defenum Colour :red :green)
        (defn paint [(c :type Colour)] :returns Integer 1)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(x :type Number)] :returns Integer (whole x))")]
    [InlineData("(defn f [(x :type Number)] :returns Integer (real x))")]
    [InlineData("(defn f [(x :type Number)] :returns Integer x)")]
    [InlineData("(defn f [(x :type {:name (Optional String)})] :returns Integer (named x))")]
    [InlineData("(defn f [(x :type {:age Integer})] :returns Integer (named x))")]
    [InlineData("(defn f [(x :type Object)] :returns Integer (text x))")]
    [InlineData("(defn f [(x :type (Seq Integer))] :returns Integer (listed x))")]
    [InlineData("(defn f [(x :type Keyword)] :returns Integer (paint x))")]
    [InlineData("(defn f [(x :type (List Number))] :returns Integer (listed x))")]
    [InlineData("(defn src [] :returns Number 1)\n(defn f [] :returns Integer (whole (src)))")]
    [InlineData("(defrecord Box [(v :type Number)])\n(defn f [(b :type Box)] :returns Integer (whole (:v b)))")]
    public void A_broader_declared_type_is_reported(string source) =>
        Assert.Equal("other-case", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [(x :type Integer)] :returns Integer (small x))")]
    [InlineData("(defn f [(ready :type Boolean)] :returns Integer (whole (if ready 1 2.5)))")]
    [InlineData("(defn f [(x :type Integer)] :returns Integer (whole (+ x 1.5)))")]
    [InlineData("(defn f [(x :type Map)] :returns Integer (named x))")]
    [InlineData("(defn f [(x :type List)] :returns Integer (listed x))")]
    [InlineData("(defn f [(x :type Seq)] :returns Integer (items x))")]
    [InlineData("(defn total [(s :type (Seq Integer))] :returns Integer 1)\n(defn f [(x :type List)] :returns Integer (total x))")]
    [InlineData("(defn f [(x :type Number)] :returns Integer (if (integer? x) (whole x) 0))")]
    [InlineData("(defn f [(x :type Integer)] :returns Integer (thing x))")]
    public void What_is_an_exception_is_not_reported(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [x] :returns Integer (thing x))")]
    [InlineData("(defn f [(x :type Any)] :returns Integer (thing x))")]
    public void An_unknown_value_for_Object_is_reported(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defn f [x] :returns Integer (either x))")]
    [InlineData("(defn f [x] :returns Integer (call x))")]
    public void An_unknown_value_that_anything_fits_or_for_a_function_is_not(string source) => Assert.Empty(Found(
        "(defn either [(o :type (or Object nil))] :returns Integer 1)\n(defn call [(g :type Function)] :returns Integer 1)\n"
        + source));
}
