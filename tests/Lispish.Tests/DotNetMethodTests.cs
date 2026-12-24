using Lispish;

namespace Lispish.Tests;

public class DotNetStaticMethodTests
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

    [Theory]
    [InlineData("(System.Math:Max 3 7)", "7")]
    [InlineData("(System.Math:Abs -2.5)", "2.5")]
    [InlineData("(System.Math:Abs -2.5M)", "2.5M")]
    [InlineData("(System.Math:Sqrt 16)", "4.0")] // an int is accepted where only a double will do
    [InlineData("(System.Math:Max 3 7b)", "7")]
    [InlineData("(System.Int32:Parse \"42\")", "42")]
    [InlineData("(System.Char:IsDigit #\\5)", "true")]
    [InlineData("(System.String:IsNullOrEmpty nil)", "true")]
    [InlineData("(System.String:Join \", \" \"a\" \"b\")", "\"a, b\"")] // params
    [InlineData("(System.String:Format \"{0}-{1}\" 1 :k)", "\"1-:k\"")] // anything is an object
    [InlineData("(System.Convert:ToInt32 \"ff\" 16)", "255")] // a long narrows to an int when it fits
    [InlineData("(Lispish.Tests.MethodFixture:Optional 1)", "11")]
    [InlineData("(Lispish.Tests.MethodFixture:Optional 1 2)", "3")]
    [InlineData("(Lispish.Tests.MethodFixture:Nothing)", "nil")] // void
    [InlineData("(Lispish.Tests.MethodFixture:Same '(1 2))", "(1 2)")]
    [InlineData("(map System.Math:Abs '(-1 2 -3))", "(1 2 3)")] // a method is a function
    [InlineData("(define abs System.Math:Abs) (abs -4)", "4")]
    [InlineData("System.Math:Abs", "#<builtin System.Math:Abs>")]
    public void Calls(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("No System.Math:Sqrt method takes (\"4\")", "(System.Math:Sqrt \"4\")")]
    [InlineData("No System.Math:Sqrt method takes ()", "(System.Math:Sqrt)")]
    [InlineData("No Lispish.Tests.MethodFixture:Small method takes (300)", "(Lispish.Tests.MethodFixture:Small 300)")]
    [InlineData("Lispish.Tests.MethodFixture:Either is ambiguous for (nil)", "(Lispish.Tests.MethodFixture:Either nil)")]
    [InlineData("Lispish.Tests.MethodFixture:Fail failed: it broke", "(Lispish.Tests.MethodFixture:Fail)")]
    public void Errors(string message, string source) => Fails(message, source);
}

public static class MethodFixture
{
    public static int Optional(int a, int b = 10) => a + b;
    public static void Nothing() { }
    public static object Same(object x) => x;
    public static int Small(byte x) => x;
    public static int Either(string? x) => 1;
    public static int Either(int[]? x) => 2;
    public static void Fail() => throw new InvalidOperationException("it broke");
}

public class DotNetInstanceMemberTests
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

    [Theory]
    [InlineData("(.ToUpper \"abc\")", "\"ABC\"")]
    [InlineData("(.Substring \"abcdef\" 1 3)", "\"bcd\"")]
    [InlineData("(.Length \"abc\")", "3")] // a property
    [InlineData("(.CompareTo 5 3)", "1")]
    [InlineData("(.Year (System.DateTime:Parse \"2026-12-11\"))", "2026")]
    [InlineData("(.Chars \"abc\" 1)", "#\\b")] // an indexer
    [InlineData("(.Length (.Split \"a,b\" #\\,))", "2")]
    [InlineData("(map .Length '(\"a\" \"bb\"))", "(1 2)")] // a member is a function
    [InlineData("(map .ToUpper '(\"a\" \"b\"))", "(\"A\" \"B\")")]
    [InlineData(".Length", "#<builtin .Length>")]
    [InlineData("(define (.twice x) (* 2 x)) (.twice 4)", "8")] // a definition comes first
    public void Members(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("System.String has no public instance member named Nope", "(.Nope \"a\")")]
    [InlineData("No .Substring method takes (\"x\")", "(.Substring \"abc\" \"x\")")]
    [InlineData(".Length needs an object to be used on", "(.Length)")]
    [InlineData("Cannot use .Length on nil", "(.Length nil)")]
    [InlineData("Cannot use .Length on (1 2)", "(.Length '(1 2))")]
    [InlineData("System.String.Length is not a method", "(.Length \"a\" 1)")]
    [InlineData(".Substring failed: startIndex cannot be larger than length of string. (Parameter 'startIndex')",
        "(.Substring \"a\" 5)")]
    public void Errors(string message, string source) => Fails(message, source);
}

public class DotNetConstructionTests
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

    [Theory]
    [InlineData("(new System.Text.StringBuilder)", "#<System.Text.StringBuilder>")]
    [InlineData("(.ToString (new System.Text.StringBuilder \"abc\"))", "\"abc\"")]
    [InlineData("(define b (new System.Text.StringBuilder)) (.Append b \"a\") (.Append b 1) (.ToString b)", "\"a1\"")]
    [InlineData("(new System.String #\\a 3)", "\"aaa\"")] // a string is a Lispish value
    [InlineData("(new System.Int32)", "0")] // a struct has no need of a constructor
    [InlineData("(.Year (new System.DateTime 2026 12 11))", "2026")]
    public void Constructs(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("new expects (new Type argument...)", "(new)")]
    [InlineData("new expects (new Type argument...)", "(new \"System.String\")")]
    [InlineData("Unknown .NET type: No.Such", "(new No.Such)")]
    [InlineData("System.Math cannot be constructed", "(new System.Math)")]
    [InlineData("System.IO.Stream cannot be constructed", "(new System.IO.Stream)")]
    [InlineData("System.Collections.Generic.List<> needs type arguments", "(new System.Collections.Generic.List<>)")]
    [InlineData("No new System.Text.StringBuilder method takes (:a)", "(new System.Text.StringBuilder :a)")]
    public void Errors(string message, string source) => Fails(message, source);
}

public class DotNetSetTests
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

    [Theory]
    [InlineData("(set! Lispish.Tests.SetFixture:Property 5) Lispish.Tests.SetFixture:Property", "5")]
    [InlineData("(set! Lispish.Tests.SetFixture:Field \"a\") Lispish.Tests.SetFixture:Field", "\"a\"")]
    [InlineData("(set! Lispish.Tests.SetFixture:Cleared nil)", "nil")] // the value set is the result
    [InlineData("(define b (new System.Text.StringBuilder \"abc\")) (set! (.Length b) 1) (.ToString b)", "\"a\"")]
    [InlineData("(define b (new System.Text.StringBuilder \"abc\")) (set! (.Chars b 0) #\\x) (.ToString b)", "\"xbc\"")]
    [InlineData("(define f (new Lispish.Tests.SetFixture)) (set! (.Count f) 3) (.Count f)", "3")] // a field
    [InlineData("(define f (new Lispish.Tests.SetFixture)) (set! (.Item f \"k\") 2) (.Item f \"k\")", "2")]
    public void Sets(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("set! expects (set! place value), where a place is a variable, Type:Member or (.Member object)", "(set! 5 1)")]
    [InlineData("set! expects (set! place value), where a place is a variable, Type:Member or (.Member object)",
        "(set! System.Math:PI)")]
    [InlineData("System.Math:PI cannot be set", "(set! System.Math:PI 3)")]
    [InlineData(".Length cannot be set", "(set! (.Length \"abc\") 1)")]
    [InlineData("Lispish.Tests.SetFixture:Initial cannot be set", "(set! Lispish.Tests.SetFixture:Initial 1)")]
    [InlineData(".Name cannot be set", "(set! (.Name (new Lispish.Tests.SetFixture)) \"x\")")] // init only
    [InlineData("Lispish.Tests.SetFixture:Property cannot be set to \"x\"",
        "(set! Lispish.Tests.SetFixture:Property \"x\")")]
    [InlineData("System.Math has no public static member named Nope", "(set! System.Math:Nope 1)")]
    [InlineData("Lispish.Tests.SetFixture has no public instance member named Nope",
        "(set! (.Nope (new Lispish.Tests.SetFixture)) 1)")]
    public void Errors(string message, string source) => Fails(message, source);
}

public class SetFixture
{
    private readonly Dictionary<string, int> _items = new();
    public static int Property { get; set; }
    public static string? Field;
    public static string? Cleared; // the cases of a theory run at once, so each sets its own
    public static readonly int Initial = 0;
    public int Count;
    public string Name { get; init; } = "";

    public int this[string key]
    {
        get => _items[key];
        set => _items[key] = value;
    }
}

public class DotNetClosedGenericTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(new System.Collections.Generic.List<System.Int32>)",
        "#<System.Collections.Generic.List<System.Int32>>")]
    [InlineData("(define l (new System.Collections.Generic.List<System.Int32>)) (.Add l 4) (.Item l 0)", "4")]
    [InlineData("(define d (new System.Collections.Generic.Dictionary<System.String,System.Int32>)) "
        + "(set! (.Item d \"a\") 1) (.Item d \"a\")", "1")]
    [InlineData("(.Count (new System.Collections.Generic.Dictionary<System.String,"
        + "System.Collections.Generic.List<System.Int32>>))", "0")]
    [InlineData("System.Collections.Generic.Comparer<System.Int32>:Default",
        "#<System.Collections.Generic.GenericComparer<System.Int32>>")]
    public void TypeArgumentsCanBeGiven(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(new System.Collections.Generic.List<No.Such>)")]
    [InlineData("(new System.Nullable<System.String>)")] // breaks the constraint
    public void BadTypeArguments(string source) =>
        Assert.StartsWith("Unknown .NET type", Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Fact]
    public void StaticMethodsAreCompleted()
    {
        using var own = new Evaluator();
        var completions = new Completer(own).Complete("(System.Math:Sq", 15);
        Assert.Equal(["Sqrt"], completions.Items);
    }
}
