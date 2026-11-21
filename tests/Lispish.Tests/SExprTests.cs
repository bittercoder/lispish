using System.Collections.Immutable;
using System.Numerics;
using System.Text;
using Lispish;

namespace Lispish.Tests;

public class SExprTests
{
    [Theory]
    [InlineData(0L, "0")]
    [InlineData(-42L, "-42")]
    [InlineData(long.MaxValue, "9223372036854775807")]
    public void IntValue_ToSyntax(long value, string expected) =>
        Assert.Equal(expected, new IntValue(value).ToSyntax());

    [Theory]
    [InlineData("0", "0N")]
    [InlineData("42", "42N")]
    [InlineData("-42", "-42N")]
    [InlineData("123456789012345678901234567890", "123456789012345678901234567890N")]
    public void BigIntValue_ToSyntax(string value, string expected) =>
        Assert.Equal(expected, new BigIntValue(BigInteger.Parse(value)).ToSyntax());

    [Theory]
    [InlineData(1, 2, "1/2")]
    [InlineData(-3, 4, "-3/4")]
    [InlineData(3, -4, "-3/4")]
    [InlineData(2, 4, "1/2")]
    [InlineData(-6, -8, "3/4")]
    public void Ratio_IsReducedAndSignNormalized(int numerator, int denominator, string expected) =>
        Assert.Equal(expected, Numbers.Ratio(numerator, denominator).ToSyntax());

    [Fact]
    public void Ratio_WholeNumbersCollapseToIntegers()
    {
        Assert.Equal(new IntValue(2), Numbers.Ratio(4, 2));
        Assert.Equal(new IntValue(-3), Numbers.Ratio(6, -2));
        Assert.Equal(new IntValue(0), Numbers.Ratio(0, 5));
    }

    [Fact]
    public void Ratio_ZeroDenominator_Throws() =>
        Assert.Throws<DivideByZeroException>(() => Numbers.Ratio(1, 0));

    [Fact]
    public void Ratio_HasValueEquality()
    {
        Assert.Equal(Numbers.Ratio(1, 2), Numbers.Ratio(2, 4));
        Assert.NotEqual(Numbers.Ratio(1, 2), Numbers.Ratio(1, 3));
        Assert.Equal(Numbers.Ratio(1, 2).GetHashCode(), Numbers.Ratio(3, 6).GetHashCode());
    }

    [Fact]
    public void Numbers_Integer_ChoosesSmallestRepresentation()
    {
        Assert.Equal(new IntValue(5), Numbers.Integer(5));
        Assert.Equal(new IntValue(long.MaxValue), Numbers.Integer(long.MaxValue));
        Assert.Equal(new IntValue(long.MinValue), Numbers.Integer(long.MinValue));
        Assert.Equal(new BigIntValue(new BigInteger(long.MaxValue) + 1), Numbers.Integer(new BigInteger(long.MaxValue) + 1));
    }

    [Theory]
    [InlineData("1.5", "1.5M")]
    [InlineData("3", "3M")]
    [InlineData("-0.25", "-0.25M")]
    [InlineData("1.50", "1.50M")]
    public void DecimalValue_ToSyntax(string value, string expected) =>
        Assert.Equal(expected, new DecimalValue(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)).ToSyntax());

    [Fact]
    public void FloatValue_ToSyntax_UsesInvariantCulture() =>
        Assert.Equal("2.5f", new FloatValue(2.5f).ToSyntax());

    [Theory]
    [InlineData(1.5, "1.5")]
    [InlineData(2.0, "2.0")]
    [InlineData(-0.25, "-0.25")]
    [InlineData(0.0, "0.0")]
    [InlineData(1e20, "1E+20")]
    [InlineData(1.5e-7, "1.5E-07")]
    [InlineData(double.NaN, "##NaN")]
    [InlineData(double.PositiveInfinity, "##Inf")]
    [InlineData(double.NegativeInfinity, "##-Inf")]
    public void DoubleValue_ToSyntax(double value, string expected) =>
        Assert.Equal(expected, new DoubleValue(value).ToSyntax());

    [Theory]
    [InlineData(0, "0b")]
    [InlineData(42, "42b")]
    [InlineData(255, "255b")]
    public void ByteValue_ToSyntax(byte value, string expected) =>
        Assert.Equal(expected, new ByteValue(value).ToSyntax());

    [Theory]
    [InlineData(0x61, @"#\a")]
    [InlineData(0x5A, @"#\Z")]
    [InlineData(0x28, @"#\(")]
    [InlineData(0x22, @"#\""")]
    [InlineData(0x5C, @"#\\")]
    [InlineData(0x20, @"#\space")]
    [InlineData(0x0A, @"#\newline")]
    [InlineData(0x09, @"#\tab")]
    [InlineData(0x0D, @"#\return")]
    [InlineData(0x00, @"#\nul")]
    [InlineData(0x07, @"#\x7")]
    [InlineData(0xA0, @"#\xa0")]
    [InlineData(0xE9, @"#\é")]
    [InlineData(0x1F600, @"#\😀")]
    public void CharacterValue_ToSyntax(int codePoint, string expected) =>
        Assert.Equal(expected, new CharacterValue(new Rune(codePoint)).ToSyntax());

    [Fact]
    public void NumericTypes_AreDistinctWhenEqualInValue()
    {
        SExprBase[] all =
        [
            new IntValue(1), new BigIntValue(1), new DecimalValue(1m), new FloatValue(1f), new DoubleValue(1d),
            new ByteValue(1), new CharacterValue(new Rune(1))
        ];
        Assert.Equal(all.Length, all.Distinct().Count());
    }

    [Fact]
    public void Constants_ToSyntax()
    {
        Assert.Equal("nil", NilValue.Instance.ToSyntax());
        Assert.Equal("true", BooleanValue.True.ToSyntax());
        Assert.Equal("false", new BooleanValue(false).ToSyntax());
    }

    [Fact]
    public void Constants_HaveValueEquality()
    {
        Assert.Equal(BooleanValue.True, new BooleanValue(true));
        Assert.NotEqual(BooleanValue.True, BooleanValue.False);
        Assert.NotEqual<SExprBase>(NilValue.Instance, new List());
        Assert.NotEqual<SExprBase>(NilValue.Instance, BooleanValue.False);
    }

    [Theory]
    [InlineData("a", ":a")]
    [InlineData("foo-bar", ":foo-bar")]
    public void Keyword_ToSyntax(string name, string expected) =>
        Assert.Equal(expected, new KeywordValue(name).ToSyntax());

    [Fact]
    public void Keyword_IsNotASymbol() =>
        Assert.NotEqual<SExprBase>(new KeywordValue("a"), new Symbol("a"));

    [Fact]
    public void QualifiedSymbol_ToSyntax()
    {
        Assert.Equal("pkg:name", new Symbol("name", "pkg").ToSyntax());
        Assert.Equal("pkg::name", new Symbol("name", "pkg", IsInternal: true).ToSyntax());
    }

    [Fact]
    public void Symbols_AreCaseSensitive() =>
        Assert.NotEqual(new Symbol("foo"), new Symbol("Foo"));

    [Theory]
    [InlineData("quote", "'x")]
    [InlineData("quasiquote", "`x")]
    [InlineData("unquote", ",x")]
    [InlineData("unquote-splicing", ",@x")]
    public void QuoteForms_PrintWithPrefixSyntax(string head, string expected) =>
        Assert.Equal(expected, new List(new Symbol(head), new Symbol("x")).ToSyntax());

    [Fact]
    public void QuoteForms_Nest() =>
        Assert.Equal("'(a ,b)",
            new List(new Symbol("quote"), new List(new Symbol("a"), new List(new Symbol("unquote"), new Symbol("b")))).ToSyntax());

    [Fact]
    public void QuoteForms_WithWrongShape_PrintAsPlainLists()
    {
        Assert.Equal("(quote)", new List(new Symbol("quote")).ToSyntax());
        Assert.Equal("(quote a b)", new List(new Symbol("quote"), new Symbol("a"), new Symbol("b")).ToSyntax());
        Assert.Equal("(pkg:quote x)", new List(new Symbol("quote", "pkg"), new Symbol("x")).ToSyntax());
    }

    [Fact]
    public void Unquote_OfAnAtSymbol_KeepsLongFormSoItDoesNotReadAsSplicing() =>
        Assert.Equal("(unquote @x)", new List(new Symbol("unquote"), new Symbol("@x")).ToSyntax());

    [Theory]
    [InlineData("\u0007", "\"\\u0007\"")]
    [InlineData("\0", "\"\\u0000\"")]
    [InlineData("\u001b", "\"\\u001b\"")]
    [InlineData("\u007f", "\"\\u007f\"")]
    [InlineData("😀", "\"😀\"")]
    [InlineData("é", "\"é\"")]
    public void StringValue_ToSyntax_EscapesControlCharactersAndLoneSurrogates(string value, string expected) =>
        Assert.Equal(expected, new StringValue(value).ToSyntax());

    [Fact]
    public void StringValue_ToSyntax_EscapesLoneSurrogates_ButKeepsValidPairs()
    {
        // Built in code: xUnit's theory data cannot carry lone surrogates.
        Assert.Equal("\"\\ud800\"", new StringValue("\ud800").ToSyntax());
        Assert.Equal("\"\\udc00x\"", new StringValue("\udc00x").ToSyntax());
        Assert.Equal("\"\\udc00\ud83d\ude00\\ud83d\"", new StringValue("\udc00\ud83d\ude00\ud83d").ToSyntax());
    }

    [Fact]
    public void Symbol_ToSyntax_IsBareName() =>
        Assert.Equal("foo", new Symbol("foo").ToSyntax());

    [Theory]
    [InlineData("hi", "\"hi\"")]
    [InlineData("", "\"\"")]
    [InlineData("a\"b", "\"a\\\"b\"")]
    [InlineData("a\\b", "\"a\\\\b\"")]
    [InlineData("a\nb\tc\r", "\"a\\nb\\tc\\r\"")]
    public void StringValue_ToSyntax_QuotesAndEscapes(string value, string expected) =>
        Assert.Equal(expected, new StringValue(value).ToSyntax());

    [Fact]
    public void List_Empty_ToSyntax() =>
        Assert.Equal("()", new List().ToSyntax());

    [Fact]
    public void List_ToSyntax_JoinsWithSpaces() =>
        Assert.Equal("(+ 1 \"x\")", new List(new Symbol("+"), new IntValue(1), new StringValue("x")).ToSyntax());

    [Fact]
    public void List_ToSyntax_Nested() =>
        Assert.Equal("(a (b (c)) 2)",
            new List(new Symbol("a"), new List(new Symbol("b"), new List(new Symbol("c"))), new IntValue(2)).ToSyntax());

    [Fact]
    public void List_CanBeConstructedFromImmutableArray()
    {
        var list = new List(ImmutableArray.Create<SExprBase>(new IntValue(1)));
        Assert.Equal("(1)", list.ToSyntax());
    }

    [Fact]
    public void List_EqualityIsStructural()
    {
        var a = new List(new Symbol("f"), new List(new IntValue(1)));
        var b = new List(new Symbol("f"), new List(new IntValue(1)));
        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void List_Inequality()
    {
        Assert.NotEqual(new List(new IntValue(1)), new List(new IntValue(2)));
        Assert.NotEqual(new List(new IntValue(1)), new List(new IntValue(1), new IntValue(1)));
        Assert.NotEqual(new List(), new List(new IntValue(1)));
    }

    [Fact]
    public void Atoms_HaveValueEquality()
    {
        Assert.Equal(new IntValue(1), new IntValue(1));
        Assert.Equal(new Symbol("x"), new Symbol("x"));
        Assert.Equal(new StringValue("s"), new StringValue("s"));
        Assert.NotEqual<SExprBase>(new IntValue(1), new DecimalValue(1m));
        Assert.NotEqual<SExprBase>(new Symbol("x"), new StringValue("x"));
    }
}
