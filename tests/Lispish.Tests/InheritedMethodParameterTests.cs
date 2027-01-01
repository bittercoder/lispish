using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of the parameters of a method in an :implements clause.</summary>
[LooseByDefault]
public sealed class InheritedMethodParameterTests
{
    private const string Shape = "(definterface IShape (Scale [this (factor Int32)] Int32))\n";

    private static List<Finding> Found(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)];

    [Theory]
    [InlineData(Shape + "(defclass Box (:implements IShape (Scale [this a b] a)))")]
    [InlineData("(defclass Names (:implements System.IComparable (CompareTo [this a b] 1)))")]
    public void A_count_that_no_inherited_method_takes_is_reported(string source) =>
        Assert.Equal("wrong-arity", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData(Shape + "(defclass Box (:implements IShape (Scale [this a] (.Substring a 1))))")]
    [InlineData("(defclass Names (:implements System.IEquatable<String> (Equals [this other] (.Nope other))))")]
    public void An_untyped_parameter_has_the_type_the_interface_gives(string source) =>
        Assert.Equal("unknown-member", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData(Shape + "(defclass Box (:implements IShape (Scale [this a] (+ a 1))))")]
    [InlineData("(defclass Names (:implements System.IComparable (CompareTo [this other] 1)) (method ToString [this] String \"n\"))")]
    [InlineData("(defclass Table (:implements System.Runtime.Serialization.SerializationBinder (BindToName [this type] (list nil nil))))")]
    [InlineData("(defclass A (method Equals [this (a Int32) (b Int32)] Boolean true))\n(defclass B (:extends A (Equals [this other] true)))")]
    public void What_fits_is_not_reported(string source) => Assert.Empty(Found(source));

    [Fact]
    public void Set_names_the_type_as_Lispish_does() =>
        Assert.Contains("a value of type Integer",
            Assert.Single(Found("(defn f [(s :type System.Text.StringBuilder)] (set! s.Capacity \"a\"))")).Hint);
}
