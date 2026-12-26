using System.Globalization;
using System.Numerics;
using System.Text;
using Lispish;

namespace Lispish.Tests;

public class ParserTests
{
    private static CharacterValue Ch(int codePoint) => new(new Rune(codePoint));
    private static BigInteger Big(string digits) => BigInteger.Parse(digits, CultureInfo.InvariantCulture);

    // ---- integers

    // #\a is Common Lisp's way of writing a character, which its reader still takes.
    private static SExprBase CommonLisp(string text) => Readers.CommonLisp.ReadOne(text);

    [Theory]
    [InlineData("42", 42L)]
    [InlineData("-7", -7L)]
    [InlineData("+7", 7L)]
    [InlineData("0", 0L)]
    [InlineData("007", 7L)]
    [InlineData("9223372036854775807", long.MaxValue)]
    [InlineData("-9223372036854775808", long.MinValue)]
    public void Parses_Integers(string text, long expected) =>
        Assert.Equal(new IntValue(expected), Parser.Parse(text));

    [Theory]
    [InlineData("9223372036854775808", "9223372036854775808")]
    [InlineData("-9223372036854775809", "-9223372036854775809")]
    [InlineData("123456789012345678901234567890", "123456789012345678901234567890")]
    public void IntegersTooLargeForLong_BecomeBigInts(string text, string expected) =>
        Assert.Equal(new BigIntValue(Big(expected)), Parser.Parse(text));

    [Theory]
    [InlineData("0N", "0")]
    [InlineData("42N", "42")]
    [InlineData("-42N", "-42")]
    [InlineData("+42N", "42")]
    [InlineData("123456789012345678901234567890N", "123456789012345678901234567890")]
    public void Parses_BigInts(string text, string expected) =>
        Assert.Equal(new BigIntValue(Big(expected)), Parser.Parse(text));

    [Theory]
    [InlineData("0xFF", 255L)]
    [InlineData("0xff", 255L)]
    [InlineData("0XFF", 255L)]
    [InlineData("0x0", 0L)]
    [InlineData("-0x10", -16L)]
    [InlineData("+0x10", 16L)]
    [InlineData("0x7FFFFFFFFFFFFFFF", long.MaxValue)]
    [InlineData("2r1010", 10L)]
    [InlineData("-2r1010", -10L)]
    [InlineData("8r17", 15L)]
    [InlineData("16rFF", 255L)]
    [InlineData("16rff", 255L)]
    [InlineData("36rZ", 35L)]
    [InlineData("36rz", 35L)]
    [InlineData("10r42", 42L)]
    [InlineData("2R11", 3L)]
    public void Parses_HexAndRadixIntegers(string text, long expected) =>
        Assert.Equal(new IntValue(expected), Parser.Parse(text));

    [Theory]
    [InlineData("0x8000000000000000", "9223372036854775808")]
    [InlineData("0xFFFFFFFFFFFFFFFF", "18446744073709551615")]
    [InlineData("0x10000000000000000", "18446744073709551616")]
    [InlineData("-0xFFFFFFFFFFFFFFFF", "-18446744073709551615")]
    [InlineData("36rZZZZZZZZZZZZZZZZ", "7958661109946400884391935")]
    public void HexAndRadixIntegers_TooLargeForLong_BecomeBigInts(string text, string expected) =>
        Assert.Equal(new BigIntValue(Big(expected)), Parser.Parse(text));

    [Fact]
    public void HexAndRadix_LongMinValue_StaysALong() =>
        Assert.Equal(new IntValue(long.MinValue), Parser.Parse("-0x8000000000000000"));

    // ---- ratios

    [Theory]
    [InlineData("1/2", 1, 2)]
    [InlineData("-3/4", -3, 4)]
    [InlineData("+3/4", 3, 4)]
    [InlineData("2/4", 1, 2)]
    [InlineData("-6/8", -3, 4)]
    [InlineData("007/014", 1, 2)]
    public void Parses_Ratios(string text, int numerator, int denominator) =>
        Assert.Equal(Numbers.Ratio(numerator, denominator), Parser.Parse(text));

    [Theory]
    [InlineData("4/2", 2L)]
    [InlineData("-6/3", -2L)]
    [InlineData("0/5", 0L)]
    [InlineData("5/1", 5L)]
    public void WholeNumberRatios_ReadAsIntegers(string text, long expected) =>
        Assert.Equal(new IntValue(expected), Parser.Parse(text));

    [Fact]
    public void Parses_BigRatios() =>
        Assert.Equal(
            Numbers.Ratio(Big("100000000000000000000"), Big("300000000000000000000000")),
            Parser.Parse("100000000000000000000/300000000000000000000000"));

    [Theory]
    [InlineData("/")]
    [InlineData("a/b")]
    [InlineData("1/")]
    [InlineData("/2")]
    [InlineData("1/2/3")]
    [InlineData("1/-2")]
    [InlineData("1/2.5")]
    [InlineData("1.5/2")]
    [InlineData("1/2f")]
    public void NotRatios_AreSymbols(string text) =>
        Assert.Equal(new Symbol(text), Parser.Parse(text));

    // ---- doubles, decimals, floats

    [Theory]
    [InlineData("1.5", 1.5)]
    [InlineData("-0.25", -0.25)]
    [InlineData("+0.25", 0.25)]
    [InlineData(".5", 0.5)]
    [InlineData("3.", 3.0)]
    [InlineData("0.0", 0.0)]
    [InlineData("1e3", 1000.0)]
    [InlineData("1E3", 1000.0)]
    [InlineData("1e+3", 1000.0)]
    [InlineData("1.5e3", 1500.0)]
    [InlineData("1.5E-3", 0.0015)]
    [InlineData("-2.5e2", -250.0)]
    [InlineData("1E+20", 1e20)]
    [InlineData(".5e1", 5.0)]
    [InlineData("3.e2", 300.0)]
    public void Parses_Doubles(string text, double expected) =>
        Assert.Equal(new DoubleValue(expected), Parser.Parse(text));

    [Fact]
    public void Parses_Double_PreservesFullPrecision() =>
        Assert.Equal(new DoubleValue(0.1 + 0.2), Parser.Parse(new DoubleValue(0.1 + 0.2).ToSyntax()));

    [Fact]
    public void Parses_SymbolicDoubles()
    {
        Assert.Equal(new DoubleValue(double.PositiveInfinity), Parser.Parse("##Inf"));
        Assert.Equal(new DoubleValue(double.NegativeInfinity), Parser.Parse("##-Inf"));
        // NaN != NaN for double, but records compare with Equals, which treats NaN as equal to itself.
        Assert.Equal(new DoubleValue(double.NaN), Parser.Parse("##NaN"));
    }

    [Theory]
    [InlineData("##")]
    [InlineData("##nan")]
    [InlineData("##Infinity")]
    [InlineData("##foo")]
    public void Parse_UnknownSymbolicValue_Throws(string text) =>
        Assert.Throws<ParseException>(() => Parser.Parse(text));

    [Theory]
    [InlineData("1.5M", "1.5")]
    [InlineData("42M", "42")]
    [InlineData("-0.25M", "-0.25")]
    [InlineData(".5M", "0.5")]
    [InlineData("3.M", "3")]
    [InlineData("1.50M", "1.50")]
    [InlineData("1.5e3M", "1500")]
    [InlineData("25e-1M", "2.5")]
    public void Parses_Decimals(string text, string expected) =>
        Assert.Equal(new DecimalValue(decimal.Parse(expected, CultureInfo.InvariantCulture)), Parser.Parse(text));

    [Theory]
    [InlineData("1.5f", 1.5f)]
    [InlineData("2f", 2f)]
    [InlineData("-0.5f", -0.5f)]
    [InlineData("1e3f", 1000f)]
    [InlineData("1.5e-2f", 0.015f)]
    public void Parses_Floats(string text, float expected) =>
        Assert.Equal(new FloatValue(expected), Parser.Parse(text));

    // ---- bytes

    [Theory]
    [InlineData("0b", 0)]
    [InlineData("42b", 42)]
    [InlineData("255b", 255)]
    [InlineData("+7b", 7)]
    [InlineData("007b", 7)]
    public void Parses_Bytes(string text, byte expected) =>
        Assert.Equal(new ByteValue(expected), Parser.Parse(text));

    // ---- characters

    [Theory]
    [InlineData(@"#\a", 'a')]
    [InlineData(@"#\Z", 'Z')]
    [InlineData(@"#\1", '1')]
    [InlineData(@"#\(", '(')]
    [InlineData(@"#\)", ')')]
    [InlineData(@"#\;", ';')]
    [InlineData(@"#\""", '"')]
    [InlineData(@"#\\", '\\')]
    [InlineData(@"#\#", '#')]
    [InlineData(@"#\ ", ' ')]
    [InlineData(@"#\space", ' ')]
    [InlineData(@"#\newline", '\n')]
    [InlineData(@"#\tab", '\t')]
    [InlineData(@"#\return", '\r')]
    [InlineData(@"#\nul", '\0')]
    [InlineData(@"#\x", 'x')]
    [InlineData(@"#\x41", 'A')]
    [InlineData(@"#\x7f", '\u007f')]
    [InlineData(@"#\xFFFF", '￿')]
    [InlineData(@"#\é", 'é')]
    [InlineData(@"#\λ", 'λ')]
    public void Parses_Characters(string text, char expected) =>
        Assert.Equal(Ch(expected), CommonLisp(text));

    [Theory]
    [InlineData(@"#\😀", 0x1F600)]       // surrogate pair in UTF-16
    [InlineData(@"#\x1F600", 0x1F600)]
    [InlineData(@"#\x10FFFF", 0x10FFFF)]
    [InlineData(@"#\x000041", 0x41)]
    [InlineData(@"#\𝄞", 0x1D11E)]       // musical G clef
    public void Parses_CharactersOutsideTheBmp(string text, int codePoint) =>
        Assert.Equal(Ch(codePoint), CommonLisp(text));

    [Fact]
    public void Parses_Characters_InsideLists_EndingAtDelimiters() =>
        Assert.Equal(
            new List(Ch('a'), Ch(' '), Ch('('), Ch('b'), Ch(0x1F600)),
            CommonLisp(@"(#\a #\space #\( #\b #\😀)"));

    [Fact]
    public void Parses_CharacterFollowedByListClose() =>
        Assert.Equal(new List(Ch('a')), CommonLisp(@"(#\a)"));

    [Fact]
    public void Parses_EmojiCharacterFollowedByListClose() =>
        Assert.Equal(new List(Ch(0x1F600)), CommonLisp(@"(#\😀)"));

    [Theory]
    [InlineData("#t")]
    [InlineData("#")]
    [InlineData("#foo")]
    public void Hash_WithoutBackslash_IsStillASymbol(string text) =>
        Assert.Equal(new Symbol(text), Parser.Parse(text));

    // ---- symbols

    [Theory]
    [InlineData("foo")]
    [InlineData("+")]
    [InlineData("-")]
    [InlineData("...")]
    [InlineData("list->vector")]
    [InlineData("set!")]
    [InlineData("1+")]
    [InlineData("f")]
    [InlineData("b")]
    [InlineData("N")]
    [InlineData("M")]
    [InlineData("1.2.3")]
    [InlineData("x1")]
    [InlineData("r2")]
    [InlineData("0x")]
    [InlineData("1e")]
    [InlineData("1ef")]
    [InlineData("1e+")]
    [InlineData("1e+M")]
    [InlineData(".")]
    [InlineData(".f")]
    [InlineData(".M")]
    [InlineData(".e5")]
    [InlineData("+f")]
    [InlineData("-b")]
    [InlineData("-N")]
    [InlineData("1.5b")]
    [InlineData("1.5N")]
    [InlineData("1d")]
    [InlineData("1.5d")]
    [InlineData("1x")]
    [InlineData("12r")]
    [InlineData("1bb")]
    [InlineData("1Nb")]
    [InlineData("100fM")]
    public void Parses_Symbols(string text) =>
        Assert.Equal(new Symbol(text), Parser.Parse(text));

    // ---- strings, lists, comments

    [Theory]
    [InlineData("\"hi\"", "hi")]
    [InlineData("\"\"", "")]
    [InlineData("\"a b ( ) ; c\"", "a b ( ) ; c")]
    [InlineData("\"a\\\"b\"", "a\"b")]
    [InlineData("\"a\\\\b\"", "a\\b")]
    [InlineData("\"a\\nb\\tc\\r\"", "a\nb\tc\r")]
    [InlineData("\"multi\nline\"", "multi\nline")]
    public void Parses_Strings(string text, string expected) =>
        Assert.Equal(new StringValue(expected), Parser.Parse(text));

    [Fact]
    public void Parses_EmptyList() =>
        Assert.Equal(new List(), Parser.Parse("()"));

    [Fact]
    public void Parses_FlatList() =>
        Assert.Equal(new List(new Symbol("+"), new IntValue(1), new IntValue(2)), Parser.Parse("(+ 1 2)"));

    [Fact]
    public void Parses_NestedList() =>
        Assert.Equal(
            new List(new Symbol("a"), new List(new Symbol("b"), new List()), new StringValue("c")),
            Parser.Parse("(a (b ()) \"c\")"));

    [Fact]
    public void Parses_ListWithoutSpacesAroundDelimiters() =>
        Assert.Equal(
            new List(new Symbol("a"), new StringValue("b"), new List(new IntValue(1))),
            Parser.Parse("(a\"b\"(1))"));

    [Fact]
    public void Parses_ListOfMixedNumbers() =>
        Assert.Equal(
            new List(new IntValue(1), new BigIntValue(2), Numbers.Ratio(1, 3), new DoubleValue(4.5), new DecimalValue(5.5m),
                new FloatValue(6.5f), new ByteValue(7), new IntValue(8)),
            Parser.Parse("(1 2N 1/3 4.5 5.5M 6.5f 7b 0x8)"));

    [Fact]
    public void Ignores_WhitespaceAndComments()
    {
        const string text = """
            ; leading comment
              (define   x ; trailing comment
                 42)   ; done
            """;
        Assert.Equal(new List(new Symbol("define"), new Symbol("x"), new IntValue(42)), Parser.Parse(text));
    }

    [Fact]
    public void ParseAll_ReturnsEachTopLevelExpression()
    {
        var result = Parser.ParseAll("1 foo (a b) \"s\"");
        Assert.Equal(
            new SExprBase[] { new IntValue(1), new Symbol("foo"), new List(new Symbol("a"), new Symbol("b")), new StringValue("s") },
            result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ; only a comment")]
    public void ParseAll_EmptyInput_ReturnsNothing(string text) =>
        Assert.Empty(Parser.ParseAll(text));

    // ---- errors

    [Theory]
    [InlineData("")]
    [InlineData("  ; nothing")]
    public void Parse_NoExpression_Throws(string text) =>
        Assert.Throws<ParseException>(() => Parser.Parse(text));

    [Theory]
    [InlineData("1 2")]
    [InlineData("(a) b")]
    [InlineData("(a))")]
    public void Parse_TrailingInput_Throws(string text) =>
        Assert.Throws<ParseException>(() => Parser.Parse(text));

    [Theory]
    [InlineData("(")]
    [InlineData("(a (b)")]
    [InlineData(")")]
    [InlineData("\"abc")]
    [InlineData("\"abc\\")]
    [InlineData("\"a\\qb\"")]
    public void Parse_Malformed_Throws(string text) =>
        Assert.Throws<ParseException>(() => Parser.ParseAll(text));

    [Theory]
    [InlineData("256b")]
    [InlineData("-1b")]
    [InlineData("99999999999b")]
    [InlineData("1e400")]
    [InlineData("-1e400")]
    [InlineData("1e50f")]
    [InlineData("1000000000000000000000000000000000000000000.0f")]
    [InlineData("1e30M")]
    [InlineData("99999999999999999999999999999999.5M")]
    [InlineData("1/0")]
    [InlineData("-5/0")]
    [InlineData("0/0")]
    [InlineData("0xG")]
    [InlineData("0x1G")]
    [InlineData("2r12")]
    [InlineData("2r102")]
    [InlineData("1r0")]
    [InlineData("37r1")]
    [InlineData("0r1")]
    [InlineData("8r9")]
    [InlineData("3rd")]
    [InlineData("0xFF.5")]
    [InlineData("2r-1")]
    public void Parse_BadNumbers_Throw(string text) =>
        Assert.Throws<ParseException>(() => Parser.Parse(text));

    [Theory]
    [InlineData(@"#\")]
    [InlineData(@"#\foo")]
    [InlineData(@"#\xZZ")]
    [InlineData(@"#\x110000")]      // beyond Unicode
    [InlineData(@"#\x1234567")]     // too many digits
    [InlineData(@"#\xD800")]        // lone surrogate is not a code point
    [InlineData(@"#\space2")]
    [InlineData("#\\\ud83d")]       // lone high surrogate
    [InlineData("#\\\ude00")]       // lone low surrogate
    public void Parse_BadCharacters_Throw(string text) =>
        Assert.Throws<ParseException>(() => CommonLisp(text));

    [Fact]
    public void ParseException_ReportsLineAndColumn()
    {
        var ex = Assert.Throws<ParseException>(() => CommonLisp("(a\n  (b\n"));
        Assert.Equal(2, ex.Line);
        Assert.Equal(3, ex.Column);
        Assert.Contains("line 2, column 3", ex.Message);
    }

    // ---- nil, booleans, keywords

    [Fact]
    public void Parses_Nil() => Assert.Equal(NilValue.Instance, Parser.Parse("nil"));

    [Fact]
    public void Parses_Booleans()
    {
        Assert.Equal(BooleanValue.True, Parser.Parse("true"));
        Assert.Equal(BooleanValue.False, Parser.Parse("false"));
        Assert.Equal(new BooleanValue(true), Parser.Parse("true"));
    }

    [Fact]
    public void Parses_Constants_InLists() =>
        Assert.Equal(
            new List(NilValue.Instance, BooleanValue.True, BooleanValue.False, new List()),
            Parser.Parse("(nil true false ())"));

    [Fact]
    public void Nil_IsNotTheEmptyList() =>
        Assert.NotEqual(Parser.Parse("nil"), Parser.Parse("()"));

    [Theory]
    [InlineData("Nil")]
    [InlineData("NIL")]
    [InlineData("True")]
    [InlineData("TRUE")]
    [InlineData("False")]
    [InlineData("FALSE")]
    [InlineData("t")]
    [InlineData("nil?")]
    [InlineData("true-ish")]
    [InlineData("nilly")]
    public void ConstantLookalikes_AreCaseSensitiveSymbols(string text) =>
        Assert.Equal(new Symbol(text), Parser.Parse(text));

    [Fact]
    public void Symbols_AreCaseSensitive()
    {
        Assert.Equal(new Symbol("foo"), Parser.Parse("foo"));
        Assert.NotEqual(Parser.Parse("foo"), Parser.Parse("Foo"));
        Assert.NotEqual(Parser.Parse("foo"), Parser.Parse("FOO"));
        Assert.NotSame(Parser.Parse("foo"), Parser.Parse("Foo"));
    }

    [Theory]
    [InlineData(":a", "a")]
    [InlineData(":foo-bar", "foo-bar")]
    [InlineData(":A", "A")]
    [InlineData(":1", "1")]
    [InlineData(":+", "+")]
    [InlineData(":a/b", "a/b")]
    [InlineData(":nil", "nil")]
    [InlineData(":true", "true")]
    [InlineData(":a?", "a?")]
    [InlineData(":é", "é")]
    public void Parses_Keywords(string text, string name) =>
        Assert.Equal(new KeywordValue(name), Parser.Parse(text));

    [Fact]
    public void Keywords_AreCaseSensitiveAndDistinctFromSymbols()
    {
        Assert.NotEqual(Parser.Parse(":a"), Parser.Parse(":A"));
        Assert.NotEqual(Parser.Parse(":a"), Parser.Parse("a"));
    }

    [Fact]
    public void Keywords_EndAtDelimiters() =>
        Assert.Equal(
            new List(new KeywordValue("a"), new KeywordValue("b"), new List(new KeywordValue("c"))),
            Parser.Parse("(:a :b(:c))"));

    [Theory]
    [InlineData(":")]
    [InlineData("::a")]
    [InlineData(":a:b")]
    [InlineData(":a:")]
    [InlineData("(:)")]
    public void Parse_BadKeywords_Throw(string text) =>
        Assert.Throws<ParseException>(() => Parser.Parse(text));

    // ---- package-qualified symbols

    [Theory]
    [InlineData("pkg:name", "name", "pkg", false)]
    [InlineData("pkg::name", "name", "pkg", true)]
    [InlineData("my-pkg:my-name", "my-name", "my-pkg", false)]
    [InlineData("std::vector", "vector", "std", true)]
    [InlineData("PKG:Name", "Name", "PKG", false)]
    [InlineData("a:+", "+", "a", false)]
    [InlineData("1:2", "2", "1", false)]
    public void Parses_PackageQualifiedSymbols(string text, string name, string package, bool isInternal) =>
        Assert.Equal(new Symbol(name, package, isInternal), Parser.Parse(text));

    [Fact]
    public void PackageQualifiedSymbols_AreCaseSensitive()
    {
        Assert.NotEqual(Parser.Parse("pkg:x"), Parser.Parse("PKG:x"));
        Assert.NotEqual(Parser.Parse("pkg:x"), Parser.Parse("pkg:X"));
        Assert.NotEqual(Parser.Parse("pkg:x"), Parser.Parse("pkg::x"));
        Assert.NotEqual(Parser.Parse("pkg:x"), Parser.Parse("x"));
    }

    [Fact]
    public void PackageQualifiedSymbols_AreEqual() =>
        Assert.Equal(Parser.Parse("pkg:name"), Parser.Parse("pkg:name"));

    [Theory]
    [InlineData("a:")]
    [InlineData("a::")]
    [InlineData("a:b:c")]
    [InlineData("a:::b")]
    [InlineData("a::b:c")]
    public void Parse_BadQualifiedSymbols_Throw(string text) =>
        Assert.Throws<ParseException>(() => Parser.Parse(text));

    // ---- quoting

    private static List Form(string head, SExprBase inner) => new(new Symbol(head), inner);

    [Fact]
    public void Parses_Quote() =>
        Assert.Equal(Form("quote", new Symbol("x")), Parser.Parse("'x"));

    [Fact]
    public void Parses_Quasiquote() =>
        Assert.Equal(Form("quasiquote", new Symbol("x")), Parser.Parse("`x"));

    [Fact]
    public void Parses_Unquote() =>
        Assert.Equal(Form("unquote", new Symbol("x")), Parser.Parse(",x"));

    [Fact]
    public void Parses_UnquoteSplicing() =>
        Assert.Equal(Form("unquote-splicing", new Symbol("x")), Parser.Parse(",@x"));

    [Fact]
    public void Parses_QuotedList() =>
        Assert.Equal(Form("quote", new List(new IntValue(1), new IntValue(2))), Parser.Parse("'(1 2)"));

    [Fact]
    public void Parses_QuotedEmptyListAndConstants()
    {
        Assert.Equal(Form("quote", new List()), Parser.Parse("'()"));
        Assert.Equal(Form("quote", NilValue.Instance), Parser.Parse("'nil"));
        Assert.Equal(Form("quote", new StringValue("s")), Parser.Parse("'\"s\""));
        Assert.Equal(Form("quote", new KeywordValue("k")), Parser.Parse("':k"));
        Assert.Equal(Form("quote", new CharacterValue(new Rune('a'))), CommonLisp(@"'#\a"));
    }

    [Fact]
    public void Parses_NestedQuotes() =>
        Assert.Equal(Form("quote", Form("quote", new Symbol("x"))), Parser.Parse("''x"));

    [Fact]
    public void Parses_QuasiquoteTemplate() =>
        Assert.Equal(
            Form("quasiquote",
                new List(new Symbol("a"), Form("unquote", new Symbol("b")), Form("unquote-splicing", new Symbol("c")))),
            Parser.Parse("`(a ,b ,@c)"));

    [Fact]
    public void Quote_AllowsWhitespaceAndCommentsBeforeTheForm() =>
        Assert.Equal(Form("quote", new Symbol("x")), Parser.Parse("' ; comment\n  #| block |# x"));

    [Fact]
    public void Quote_InsideLists() =>
        Assert.Equal(
            new List(new Symbol("a"), Form("quote", new Symbol("b")), new Symbol("c")),
            Parser.Parse("(a 'b c)"));

    [Fact]
    public void QuoteCharacters_EndSymbols()
    {
        Assert.Equal(
            new SExprBase[] { new Symbol("a"), Form("quote", new Symbol("b")) },
            Parser.ParseAll("a'b"));
        Assert.Equal(
            new SExprBase[] { new Symbol("a"), Form("unquote", new Symbol("b")) },
            Parser.ParseAll("a,b"));
        Assert.Equal(new List(new Symbol("a"), Form("quote", new Symbol("b"))), Parser.Parse("(a'b)"));
    }

    [Fact]
    public void CommaFollowedBySpaceThenAt_IsUnquoteOfAnAtSymbol() =>
        Assert.Equal(Form("unquote", Form("deref", new Symbol("x"))), Parser.Parse(", @x"));

    [Fact]
    public void QuoteCharacterLiterals_AreNotQuotes() =>
        Assert.Equal(
            new List(new CharacterValue(new Rune('\'')), new CharacterValue(new Rune('`')), new CharacterValue(new Rune(','))),
            CommonLisp(@"(#\' #\` #\,)"));

    [Fact]
    public void QuoteInsideStrings_IsLiteral() =>
        Assert.Equal(new StringValue("it's `a`, ok"), Parser.Parse("\"it's `a`, ok\""));

    [Theory]
    [InlineData("'")]
    [InlineData("`")]
    [InlineData(",")]
    [InlineData(",@")]
    [InlineData("(')")]
    [InlineData("(a ,)")]
    [InlineData("' ; only a comment")]
    [InlineData("'#| nothing |#")]
    public void Parse_QuoteWithoutAForm_Throws(string text) =>
        Assert.Throws<ParseException>(() => Parser.Parse(text));

    // ---- block comments

    [Theory]
    [InlineData("#| c |# 1")]
    [InlineData("1 #| c |#")]
    [InlineData("#||# 1")]
    [InlineData("#|| |# 1")]
    [InlineData("#| a #| b |# c |# 1")]
    [InlineData("#| a #| b #| c |# |# |# 1")]
    [InlineData("#| ; line comment inside |# 1")]
    [InlineData("#| \"unterminated string inside |# 1")]
    [InlineData("#| ( |# 1")]
    [InlineData("#|\n multi\n line\n|# 1")]
    [InlineData("#| a |# #| b |# 1")]
    [InlineData("; line\n#| block |#\n1")]
    public void SkipsBlockComments(string text) =>
        Assert.Equal(new IntValue(1), Parser.Parse(text));

    [Fact]
    public void BlockComments_BetweenListElements() =>
        Assert.Equal(
            new List(new Symbol("a"), new Symbol("b"), new Symbol("c")),
            Parser.Parse("(a #| x |# b#| not a comment |#c)".Replace("b#| not a comment |#c", "b #| y |# c")));

    [Fact]
    public void BlockCommentMarker_InsideAToken_IsPartOfTheSymbol() =>
        Assert.Equal(new Symbol("a#|x|#"), Parser.Parse("a#|x|#"));

    [Fact]
    public void BlockCommentMarker_InsideAString_IsLiteral() =>
        Assert.Equal(new StringValue("#| not a comment |#"), Parser.Parse("\"#| not a comment |#\""));

    [Fact]
    public void BlockComments_KeepLineAndColumnAccurate()
    {
        var ex = Assert.Throws<ParseException>(() => Parser.Parse("#| x\n|# (a"));
        Assert.Equal(2, ex.Line);
        Assert.Equal(4, ex.Column);
    }

    [Theory]
    [InlineData("#|")]
    [InlineData("#| never closed")]
    [InlineData("#| a #| b |# still open")]
    [InlineData("1 #| open")]
    [InlineData("#|#")]
    public void Parse_UnterminatedBlockComment_Throws(string text) =>
        Assert.Throws<ParseException>(() => Parser.ParseAll(text));

    [Fact]
    public void UnterminatedBlockComment_ReportsWhereItStarted()
    {
        var ex = Assert.Throws<ParseException>(() => Parser.Parse("(a\n  #| oops"));
        Assert.Equal(2, ex.Line);
        Assert.Equal(3, ex.Column);
    }

    // ---- unicode string escapes

    [Theory]
    [InlineData("\"\\u0041\"", "A")]
    [InlineData("\"\\u00e9\"", "é")]
    [InlineData("\"\\u00E9\"", "é")]
    [InlineData("\"a\\u0041b\"", "aAb")]
    [InlineData("\"\\u0041\\u0042\"", "AB")]
    [InlineData("\"\\u0000\"", "\0")]
    [InlineData("\"\\uffff\"", "\uffff")]
    [InlineData("\"\\ud83d\\ude00\"", "😀")]       // a surrogate pair written as two escapes
    [InlineData("\"\\u{41}\"", "A")]
    [InlineData("\"\\u{000041}\"", "A")]
    [InlineData("\"\\u{1F600}\"", "😀")]
    [InlineData("\"\\u{10FFFF}\"", "\U0010FFFF")]
    [InlineData("\"x\\u{1F600}y\\u0041\"", "x😀yA")]
    [InlineData("\"\\u0041\\n\\u{42}\\t\"", "A\nB\t")]
    [InlineData("\"😀 raw\"", "😀 raw")]
    public void Parses_UnicodeEscapes(string text, string expected) =>
        Assert.Equal(new StringValue(expected), Parser.Parse(text));

    [Fact]
    public void Parses_LoneSurrogateEscapes_AsInJson()
    {
        // Built in code: xUnit's theory data cannot carry lone surrogates.
        Assert.Equal(new StringValue(new string('\ud800', 1)), Parser.Parse("\"\\ud800\""));
        Assert.Equal(new StringValue("\udc00x"), Parser.Parse("\"\\udc00x\""));
    }

    [Theory]
    [InlineData("\"\\u\"")]
    [InlineData("\"\\u0\"")]
    [InlineData("\"\\u004\"")]
    [InlineData("\"\\u004\" ")]
    [InlineData("\"\\uZZZZ\"")]
    [InlineData("\"\\u00G0\"")]
    [InlineData("\"\\u+123\"")]
    [InlineData("\"\\u-123\"")]
    [InlineData("\"\\u 123\"")]
    [InlineData("\"\\u{}\"")]
    [InlineData("\"\\u{\"")]
    [InlineData("\"\\u{41\"")]
    [InlineData("\"\\u{110000}\"")]
    [InlineData("\"\\u{D800}\"")]
    [InlineData("\"\\u{1234567}\"")]
    [InlineData("\"\\u{G}\"")]
    [InlineData("\"\\u{-1}\"")]
    public void Parse_BadUnicodeEscapes_Throw(string text) =>
        Assert.Throws<ParseException>(() => Parser.Parse(text));

    // ---- round trips

    [Theory]
    [InlineData("42")]
    [InlineData("-3")]
    [InlineData("9223372036854775807")]
    [InlineData("-9223372036854775808")]
    [InlineData("9223372036854775808")]
    [InlineData("42N")]
    [InlineData("-123456789012345678901234567890N")]
    [InlineData("1/2")]
    [InlineData("-22/7")]
    [InlineData("1.5")]
    [InlineData("2.0")]
    [InlineData("-0.0")]
    [InlineData("1E+20")]
    [InlineData("1.5e-7")]
    [InlineData("##NaN")]
    [InlineData("##Inf")]
    [InlineData("##-Inf")]
    [InlineData("1.5M")]
    [InlineData("3M")]
    [InlineData("1.50M")]
    [InlineData("2.5f")]
    [InlineData("1.5e-7f")]
    [InlineData("200b")]
    [InlineData(@"\a")]
    [InlineData(@"\space")]
    [InlineData(@"\x7")]
    [InlineData(@"\(")]
    [InlineData(@"\😀")]
    [InlineData(@"\xa0")]
    [InlineData("foo")]
    [InlineData("Foo")]
    [InlineData("nil")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData(":a")]
    [InlineData(":Foo-bar")]
    [InlineData("pkg:name")]
    [InlineData("pkg::name")]
    [InlineData("'x")]
    [InlineData("`(a ,b ,@c)")]
    [InlineData("''x")]
    [InlineData("'()")]
    [InlineData("(quote)")]
    [InlineData("(quote a b)")]
    [InlineData("(unquote @x)")]
    [InlineData("(unquote-splicing @x)")]
    [InlineData("(a 'b `c ,d ,@e)")]
    [InlineData("\"\\u0007 bell\"")]
    [InlineData("\"\\ud800 lone\"")]
    [InlineData("\"😀 emoji\"")]
    [InlineData("\"a\\u0000b\"")]
    [InlineData("\"a\\\"b\\n\"")]
    [InlineData("()")]
    [InlineData(@"(define (sq x) (* x x) ""s"" 1.5 2f 3d 4b \z 1/3 5N 6M \😀)")]
    public void RoundTrips_ThroughToSyntax(string text)
    {
        var parsed = Parser.Parse(text);
        Assert.Equal(parsed, Parser.Parse(parsed.ToSyntax()));
    }

    [Theory]
    [InlineData("42", "42")]
    [InlineData("42N", "42N")]
    [InlineData("1/2", "1/2")]
    [InlineData("2/4", "1/2")]
    [InlineData("4/2", "2")]
    [InlineData("0xFF", "255")]
    [InlineData("2r1010", "10")]
    [InlineData("1e3", "1000.0")]
    [InlineData("3.", "3.0")]
    [InlineData("1.5M", "1.5M")]
    [InlineData("(quote x)", "'x")]
    [InlineData("(quasiquote (a (unquote b) (unquote-splicing c)))", "`(a ,b ,@c)")]
    [InlineData("(unquote @x)", ",(deref x)")]
    [InlineData("'(quote x)", "''x")]
    [InlineData("#| c |# 'x ; d", "'x")]
    [InlineData("\"\\u0041\"", "\"A\"")]
    [InlineData("\"\\u{1F600}\"", "\"😀\"")]
    [InlineData("\"\\u0007\"", "\"\\u0007\"")]
    [InlineData("\"\\ud83d\\ude00\"", "\"😀\"")]
    public void ToSyntax_IsCanonical(string text, string expected) =>
        Assert.Equal(expected, Parser.Parse(text).ToSyntax());
}
