using Lispish;

namespace Lispish.Tests;

// A method in the middle of a chain: with nothing to pass it, it is called, as a property is read. With arguments to pass,
// it has to be called first, and the error says so and shows how.
public class DotNetChainMethodTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static (string Detail, Diagnostic Explained) Fails(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.True(error.Position.IsKnown);
        return (error.Detail, error.Explain!(error.Position));
    }

    [Theory]
    [InlineData("System.IO.Directory.GetCurrentDirectory.Length", "(.Length (System.IO.Directory:GetCurrentDirectory))")]
    [InlineData("(System.IO.Directory.GetCurrentDirectory.Replace \"/\" \"|\")", "(.Replace (System.IO.Directory:GetCurrentDirectory) \"/\" \"|\")")]
    [InlineData("System.IO.Directory:GetCurrentDirectory.Length", "(.Length (System.IO.Directory:GetCurrentDirectory))")]
    [InlineData("?System.IO.Directory.GetCurrentDirectory.ToUpper.Length", "(.Length (.ToUpper (System.IO.Directory:GetCurrentDirectory)))")]
    [InlineData("System.Guid.NewGuid.ToString.Length", "36")]
    public void AStaticMethodThatTakesNothingChainsLikeAProperty(string dotted, string expected) =>
        Assert.Equal(Eval(expected), Eval(dotted));

    [Theory]
    [InlineData("(define s \"abc\") s.ToUpper.Length", "3")]
    [InlineData("(define s \"abc\") s.Trim.ToUpper.Length", "3")]
    [InlineData("(define s \"a b\") s.Split.Length", "2")]
    public void AnInstanceMethodThatTakesNothingChainsLikeAProperty(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void AStaticMethodThatNeedsArgumentsMustBeCalledFirst()
    {
        var (detail, explained) = Fails("(System.Math.Acos.CompareTo 10.0f)");
        Assert.Equal("System.Math.Acos is a method that takes arguments, so .CompareTo cannot be used on it until it is called", detail);
        Assert.Contains("(.CompareTo (System.Math.Acos <d>) 10f)", explained.Text);
        Assert.Contains("gives nothing until it is called", explained.Text);
        Assert.Equal("System.Math.Acos can be called with:", explained.ExpectedIntro);
        Assert.Equal("(d:Double)", explained.Expected);
    }

    [Theory]
    [InlineData("System.Math.Acos.CompareTo", "(.CompareTo (System.Math.Acos <d>))")]
    [InlineData("(System.Math:Acos.CompareTo 1.0)", "(.CompareTo (System.Math:Acos <d>) 1.0)")]
    [InlineData("(?System.Math.Acos.CompareTo 1.0)", "(.CompareTo (System.Math.Acos <d>) 1.0)")]
    [InlineData("(System.Math.Acos.CompareTo.ToString 1.0)", "(.ToString (.CompareTo (System.Math.Acos <d>)) 1.0)")]
    [InlineData("(System.Math.Acos.ToString.Length)", "(.Length (.ToString (System.Math.Acos <d>)))")]
    [InlineData("(let (s \"abc\") (s.Substring.Length))", "(.Length (s.Substring <startIndex>))")]
    [InlineData("(let (s \"abc\") s?.Substring.Length)", "(.Length (s?.Substring <startIndex>))")]
    [InlineData("(let (s \"abc\") (s.Trim.Substring.ToUpper 1))", "(.ToUpper (s.Trim.Substring <startIndex>) 1)")]
    [InlineData("(let (s \"abc\") (s.PadLeft.Length 5))", "(.Length (s.PadLeft <totalWidth>) 5)")]
    public void TheErrorShowsTheCallThatWasMeant(string source, string example) =>
        Assert.Contains(example, Fails(source).Explained.Text);

    [Fact]
    public void AMethodWithSeveralWaysToCallItListsThem()
    {
        var (_, explained) = Fails("(System.Math.Max.ToString)");
        Assert.Contains("(val1:Byte val2:Byte)", explained.Expected);
        Assert.Contains("(val1:Int32 val2:Int32)", explained.Expected);
    }

    [Fact]
    public void TheMethodIsBlamedBeforeAMemberThatDoesNotExist() =>
        Assert.StartsWith("System.Math.Abs is a method that takes arguments, so .Foo", Fails("(System.Math.Abs.Foo 1)").Detail);

    [Fact]
    public void AnUnknownMemberOfWhatIsNotAMethodIsStillAnUnknownMember() =>
        Assert.Equal("System.String has no public instance member named NoSuch",
            Assert.Throws<EvalException>(() => Eval("(let (s \"abc\") s.NoSuch.Length)")).Detail);

    [Fact]
    public void APropertyOrFieldIsNeverBlamed() =>
        Assert.Equal("1", Eval("(let (s \"abc\") s.Length.ToString.Length)"));

    // A method that needs arguments, read as a value with nothing after it, is not part of a chain, but is as wrong.
    [Theory]
    [InlineData("(let (s \"abc\") s.Substring)", "s.Substring", "(s.Substring <startIndex>)")]
    [InlineData("(let (s \"abc\") s?.PadLeft)", "s?.PadLeft", "(s?.PadLeft <totalWidth>)")]
    [InlineData("(let (s \"abc\") (list s.Substring))", "s.Substring", "(s.Substring <startIndex>)")]
    public void AMethodThatNeedsArgumentsReadAsAValueSaysItHasToBeCalled(string source, string called, string example)
    {
        var (detail, explained) = Fails(source);
        Assert.Equal($"{called} is a method that takes arguments, so it has to be called with them", detail);
        Assert.Contains(example, explained.Text);
    }
}
