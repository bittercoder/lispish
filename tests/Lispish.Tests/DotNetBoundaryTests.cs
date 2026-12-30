using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public enum BoundaryAccess
{
    Read,
    ReadWrite
}

public readonly record struct Metres(decimal Value)
{
    public static implicit operator Metres(decimal value) => new(value);
}

public static class BoundaryFixture
{
    public static BoundaryAccess Access { get; set; }
    public static string Show(BoundaryAccess access) => access.ToString();
    public static string MaybeShow(BoundaryAccess? access) => access?.ToString() ?? "none";
    public static string Day(DayOfWeek day) => day.ToString();
    public static int Sum(IReadOnlyDictionary<string, int> items) => items.Values.Sum();
    public static int Pairs(IEnumerable<KeyValuePair<string, int>> items) => items.Count();
    public static int Members(IReadOnlySet<int> items) => items.Count;
    public static int Read(IReadOnlyList<int> items) => items.Sum();
    public static int Array(params int[] items) => items.Sum();
    public static void Grow(IList<int> items) => items.Add(1);
    public static void Fill(Dictionary<string, int> items) => items.Clear();
    public static string Offset(DateTimeOffset at) => at.Year.ToString();
    public static string Length(Metres metres) => metres.Value.ToString();
}

public class DotNetBoundaryTests
{
    [Theory]
    [InlineData("(Lispish.Tests.BoundaryFixture:Show :read-write)", "\"ReadWrite\"")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Show :read)", "\"Read\"")]
    [InlineData("(Lispish.Tests.BoundaryFixture:MaybeShow :read)", "\"Read\"")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Day :monday)", "\"Monday\"")]
    [InlineData("(set! Lispish.Tests.BoundaryFixture:Access :read-write) (Lispish.Tests.BoundaryFixture:Show Lispish.Tests.BoundaryFixture:Access)", "\"ReadWrite\"")]
    public void A_keyword_names_an_enum_member(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void A_keyword_that_names_no_member_is_refused() => Fails(
        "No Lispish.Tests.BoundaryFixture:Show method takes (:raed)", "(Lispish.Tests.BoundaryFixture:Show :raed)");

    [Theory]
    [InlineData("(case (.DayOfWeek (new System.DateTime 2026 1 5)) System.DayOfWeek:Monday 1 2)", "1")]
    [InlineData("(case (.DayOfWeek (new System.DateTime 2026 1 6)) System.DayOfWeek:Monday 1 2)", "2")]
    [InlineData("(case (.DayOfWeek (new System.DateTime 2026 1 6)) (System.DayOfWeek:Monday System.DayOfWeek:Tuesday) 1 2)", "1")]
    public void Case_matches_a_static_member(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(Lispish.Tests.BoundaryFixture:Sum {\"a\" 1 \"b\" 2})", "3")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Sum {})", "0")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Pairs {\"a\" 1})", "1")]
    [InlineData("(.Count (new System.Collections.Generic.Dictionary<System.String,System.Int32> {\"a\" 1}))", "1")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Members #{1 2})", "2")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Read [1 2])", "3")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Array '(1 2))", "3")]
    public void Converts_to_what_cannot_be_written_to(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(Lispish.Tests.BoundaryFixture:Offset (new System.DateTime 2026 1 5))", "\"2026\"")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Length 2)", "\"2\"")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Length 2.5M)", "\"2.5\"")]
    public void Uses_implicit_operators(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(Lispish.Tests.CollectionFixture:Total '(1 2))")]
    [InlineData("(Lispish.Tests.CollectionFixture:Size #{\"a\"})")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Grow [1])")]
    [InlineData("(Lispish.Tests.BoundaryFixture:Fill {\"a\" 1})")]
    public void Does_not_copy_into_a_mutable_collection(string source) =>
        Assert.Contains("method takes", Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Theory]
    [InlineData("(Lispish.Tests.CollectionFixture:Total (new System.Collections.Generic.List<System.Int32> '(1 2)))", "3")]
    [InlineData("(Lispish.Tests.CollectionFixture:Total (cast System.Collections.Generic.List<System.Int32> '(1 2)))", "3")]
    [InlineData("(.Count (cast System.Collections.Generic.IList<System.Int32> '(1 2)))", "2")]
    public void Copies_when_asked(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(System.Collections.Generic.CollectionExtensions:GetValueOrDefault {\"a\" 1} \"a\")", "1")]
    [InlineData("(System.Linq.Enumerable:Count {\"a\" 1})", "1")]
    public void Infers_type_arguments_from_maps(string source, string expected) => Assert.Equal(expected, Eval(source));
}
