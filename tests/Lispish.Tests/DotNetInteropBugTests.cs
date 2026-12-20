using Lispish;

namespace Lispish.Tests;

public class DotNetInteropBugTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    // Lists are converted element by element, so .NET never sees Lispish's own objects as elements.
    [Theory]
    [InlineData("(System.String:Join \", \" (list \"a\" \"b\"))", "\"a, b\"")]
    [InlineData("(System.String:Join \", \" (list 1 2))", "\"1, 2\"")]
    [InlineData("(System.String:Join \", \" (list \"a\" 1))", "\"a, 1\"")]
    [InlineData("(System.String:Join \", \" (map .ToUpper (list \"a\" \"b\")))", "\"A, B\"")] // a lazy sequence
    [InlineData("(System.String:Concat (list \"a\" \"b\"))", "\"ab\"")]
    [InlineData("(.Count (new System.Collections.Generic.List<System.Int32> (list 1 2)))", "2")]
    [InlineData("(System.String:Format \"{0}\" (list 1 2))", "\"(1 2)\"")] // as an object it stays a list
    [InlineData("(Lispish.Tests.BugFixture:Sum (list 1 2))", "3")]
    public void Lists(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AListWithTheWrongElementsIsRefused() => Fails(
        "No Lispish.Tests.BugFixture:Sum method takes ((\"a\"))", "(Lispish.Tests.BugFixture:Sum (list \"a\"))");

    [Theory]
    [InlineData("(define h (new Lispish.Tests.BugFixture)) (set! (.X (.Point h)) 5)")]
    [InlineData("(set! (.X Lispish.Tests.BugFixture:Shared) 5)")]
    [InlineData("(define h (new Lispish.Tests.BugFixture)) (set! (.X (.GetPoint h)) 5)")]
    public void SettingAMemberOfAStructCopyIsRefused(string source) => Fails(
        ".X cannot be set on a copy of a struct; give the copy a name, change it, and set it back", source);

    [Theory]
    [InlineData("(define h (new Lispish.Tests.BugFixture)) (define p (.Point h)) (set! (.X p) 5) "
        + "(set! (.Point h) p) (.X (.Point h))", "5")]
    [InlineData("(define h (new Lispish.Tests.BugFixture)) (set! (.Name (.Child h)) \"c\") (.Name (.Child h))",
        "\"c\"")] // a class is not copied
    public void OtherMembersCanStillBeSet(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(Lispish.Tests.BugFixture:Spanned \"ab\")", "2")]
    [InlineData("(Lispish.Tests.BugFixture:Spanned \"ab\" System.Threading.CancellationToken:None)", "2")]
    public void OptionalStructArgumentsOfSpanMethods(string source, string expected) =>
        Assert.Equal(expected, Eval(source));
}

public struct BugPoint
{
    public int X { get; set; }
}

public class BugChild
{
    public string Name { get; set; } = "";
}

public class BugFixture
{
    public static BugPoint Shared { get; set; }
    public BugPoint Point { get; set; }
    public BugPoint GetPoint() => Point;
    public BugChild Child { get; } = new();
    public static int Sum(int[] items) => items.Sum();
    public static int Spanned(ReadOnlySpan<char> text, CancellationToken token = default,
        DateTime when = default, DayOfWeek day = DayOfWeek.Friday, int? n = null) => text.Length;
}
