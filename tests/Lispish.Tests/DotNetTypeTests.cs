using Lispish.LanguageServer;
using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DotNetTypeTests
{
    private const string At = "(defn at [(when :type System.DateTimeOffset)] :returns Integer when.Year) ";

    private const string Read = "(defn read [(c :type (or System.Int32 String))] :returns Integer (match c (Int32 q) q (String s) 0)) ";

    private const string Day = "(defn day [(c :type (or System.DayOfWeek String))] :returns Integer "
        + "(match c (System.DayOfWeek q) (cast Int32 q) (String s) 0)) ";

    [Theory]
    [InlineData("(matches? System.DateTimeOffset System.DateTime.Now)", "false")]
    [InlineData("(matches? System.DateTime System.DateTime.Now)", "true")]
    [InlineData("(matches? System.IComparable System.DateTime.Now)", "true")]
    [InlineData("(matches? System.IO.Stream (new System.IO.MemoryStream))", "true")]
    [InlineData("(matches? System.Int32 5)", "true")]
    [InlineData("(matches? System.Int32 3000000000)", "false")]
    [InlineData("(matches? System.Byte 300)", "false")]
    [InlineData("(matches? System.Numerics.BigInteger 5)", "true")]
    [InlineData("(matches? System.Int128 100000000000000000000N)", "true")]
    [InlineData("(matches? System.UInt128 -1)", "false")]
    [InlineData("(matches? System.Collections.Generic.IReadOnlyList<System.Nullable<Int32>> [1 nil])", "true")]
#if NET11_0_OR_GREATER
    [InlineData("(do (defunion V int string) (match (new V 5) (Int64 n) n (String s) 0))", "5")]
#endif
    [InlineData("(matches? System.DayOfWeek :monday)", "true")]
    [InlineData("(matches? System.DayOfWeek 1)", "false")]
    [InlineData("(matches? System.Func<Int32,Int32> inc)", "true")]
    [InlineData("(matches? System.Func<Int32,Int32> 1)", "false")]
    [InlineData("(matches? System.Collections.Generic.IReadOnlyList<Int32> [1 2])", "true")]
    [InlineData("(matches? System.Collections.Generic.IReadOnlyList<Int32> [\"a\"])", "false")]
    [InlineData("(matches? System.Collections.Generic.IReadOnlyList<System.DateTimeOffset> [System.DateTime.Now])", "false")]
    [InlineData("(matches? System.Collections.Generic.IEnumerable<Int32> (map inc [1 2]))", "true")]
    [InlineData("(matches? System.Collections.Generic.IReadOnlySet<Int32> #{1})", "true")]
    [InlineData("(matches? System.Collections.Generic.IReadOnlyList<Int32> #{1})", "false")]
    [InlineData("(matches? System.Collections.Generic.IReadOnlyDictionary<String,Int32> {\"a\" 1})", "true")]
    [InlineData("(matches? System.Collections.Generic.List<Int32> [1])", "false")]
    [InlineData("(matches? System.Int32[] [1])", "false")]
    public void A_value_has_to_be_of_the_type(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData(At + "(at \"2027-01-02\")")]
    [InlineData("(defn at [] :returns System.DateTimeOffset \"2027-01-02\") (at)")]
    [InlineData("(defrecord P [(x :type System.DateTimeOffset)]) (P \"2027-01-02\")")]
    public void What_has_no_implicit_conversion_is_refused_when_run_and_in_both_modes(string source)
    {
        foreach (var mode in (string[])["loose", "strict"])
            Assert.Contains(Check(mode, source), f => f.Severity == 1);
        Assert.Throws<EvalException>(() => Eval(source));
    }

    [Theory]
    [InlineData(At + "(at (new System.DateTime 2027 1 1))", "2027")]
    [InlineData("(defrecord P [(x :type System.DateTimeOffset)]) (.Year (:x (P (new System.DateTime 2027 1 1))))", "2027")]
    public void What_dotnet_converts_implicitly_arrives_converted(string source, string expected)
    {
        Assert.Equal(expected, Eval(source));
        Assert.DoesNotContain(Check("strict", source), f => f.Message.Contains("must be"));
    }

    [Theory]
    [InlineData(Read + "(read 5)", "5")]
    [InlineData(Day + "(day :monday)", "1")]
    [InlineData("(match 5 (System.Int32 q) q _ 0)", "5")]
    [InlineData("(match 3000000000 (Int32 q) 1 (Int64 q) 2)", "2")]
    [InlineData("(match inc (System.Func<Int32,Int32> f) (f 1) _ 0)", "2")]
    [InlineData("(match [1 2] (System.Collections.Generic.IReadOnlyList<Int32> l) (count l) _ 0)", "2")]
    public void A_type_pattern_takes_what_fits_its_type(string source, string expected)
    {
        Assert.Equal(expected, Eval(source));
        Assert.DoesNotContain(Check("strict", source), f => f.Severity == 1);
    }

    [Theory]
    [InlineData("(defn k [(c :type (or System.Func<Int32,Int32> String))] :returns Integer "
        + "(match c (System.Func<Int32,Int32> q) 1 (String s) 2)) (k \"a\")")]
    [InlineData("(matches? System.Func<Int32,Int32> inc)")]
    public void A_delegate_type_can_be_checked_without_running(string source) =>
        Assert.DoesNotContain(Check("strict", source), f => f.Severity == 1);

    [Theory]
    [InlineData("(defn f [(d :type (or System.DayOfWeek String))] d) (str (type-of (f :monday)))")]
    [InlineData("(defn f [(d :type (or System.DayOfWeek nil))] d) (str (type-of (f :monday)))")]
    [InlineData("(defrecord P [(d :type (or String System.DayOfWeek))]) (str (type-of (:d (P :monday))))")]
    public void An_enum_keyword_is_converted_inside_a_choice(string source) =>
        Assert.Equal("\"System.DayOfWeek\"", Eval(source));

    [Fact]
    public void A_keyword_that_a_choice_takes_as_it_is_stays_a_keyword() =>
        Assert.Equal(":monday", Eval("(defn f [(d :type (or System.DayOfWeek Keyword))] d) (f :monday)"));

    private static IEnumerable<Finding> Check(string mode, string source) =>
        new Checker(() => new Evaluator()).CheckText($"(language :types :{mode})\n{source}");
}
