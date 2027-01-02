using Lispish;

namespace Lispish.Tests;

public class DotNetSpanTests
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

    private const string Array = "(def a (.Split \"c,a,b\" \\,)) ";

    [Theory]
    [InlineData("(Lispish.Tests.SpanFixture:Length \"abc\")", "3")] // a string is a span of characters
    [InlineData("(Lispish.Tests.SpanFixture:Length nil)", "0")]
    [InlineData("(Lispish.Tests.SpanFixture:Length (.ToCharArray \"ab\"))", "2")]
    [InlineData(Array + "(Lispish.Tests.SpanFixture:Join a)", "\"c+a+b\"")]
    [InlineData(Array + "(Lispish.Tests.SpanFixture:Reverse a) (.GetValue a 0)", "\"b\"")] // writes reach the array
    [InlineData("(Lispish.Tests.SpanFixture:Middle \"abcd\")", "\"bc\"")] // a span of characters comes back as a string
    [InlineData("(.Length (Lispish.Tests.SpanFixture:Tail (.Split \"a,b\" \\,)))", "1")] // others as arrays
    [InlineData("(Lispish.Tests.SpanFixture:Parse \"12\")", "(true 12)")] // with out
    [InlineData("(Lispish.Tests.SpanFixture:Optional \"a\")", "3")]
    [InlineData("(Lispish.Tests.SpanFixture:Which \"a\")", "\"string\"")] // a closer overload wins
    [InlineData("(Lispish.Tests.SpanFixture:Which nil)", "\"string\"")]
    [InlineData("(Lispish.Tests.SpanFixture:First \"xy\")", "\\x")] // T is inferred
    [InlineData("(.Count (new Lispish.Tests.SpanFixture \"abc\"))", "3")] // constructors
    [InlineData("(.Add (new Lispish.Tests.SpanFixture \"abc\") \"de\")", "5")] // instance methods
    [InlineData("(System.MemoryExtensions:IndexOf \"abc\" \\b)", "1")]
    public void Calls(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("No Lispish.Tests.SpanFixture:Reverse method takes (\"ab\")", // a string can't be written to
        "(Lispish.Tests.SpanFixture:Reverse \"ab\")")]
    [InlineData("Lispish.Tests.SpanFixture:Fail failed: it broke", "(Lispish.Tests.SpanFixture:Fail \"a\")")]
    [InlineData("Lispish.Tests.SpanFixture:Refuse failed: too short", "(Lispish.Tests.SpanFixture:Refuse \"a\")")]
    [InlineData("Lispish.Tests.SpanFixture:Missing failed: the dictionary has no key \"a\"",
        "(Lispish.Tests.SpanFixture:Missing \"a\")")]
    public void Errors(string message, string source) => Fails(message, source);
}

public class SpanFixture
{
    public int Count { get; }
    public SpanFixture(ReadOnlySpan<char> text) => Count = text.Length;
    public int Add(ReadOnlySpan<char> more) => Count + more.Length;

    public static int Length(ReadOnlySpan<char> text) => text.Length;
    public static string Join(ReadOnlySpan<string> items) => string.Join("+", items.ToArray());
    public static void Reverse<T>(Span<T> items) => items.Reverse();
    public static ReadOnlySpan<char> Middle(string text) => text.AsSpan(1, text.Length - 2);
    public static ReadOnlySpan<string> Tail(string[] items) => items.AsSpan(1);
    public static bool Parse(ReadOnlySpan<char> text, out int value) => int.TryParse(text, out value);
    public static int Optional(ReadOnlySpan<char> text, int extra = 2) => text.Length + extra;
    public static string Which(string? text) => "string";
    public static string Which(ReadOnlySpan<char> text) => "span";
    public static T First<T>(ReadOnlySpan<T> items) => items[0];
    public static void Fail(ReadOnlySpan<char> text) => throw new InvalidOperationException("it broke");
    public static void Refuse(ReadOnlySpan<char> text) => throw new ArgumentException("too short", nameof(text));
    public static int Missing(ReadOnlySpan<char> text) => new Dictionary<string, int>()[text.ToString()];
}
