using Lispish;

namespace Lispish.Tests;

public class DotNetTypeNameTests
{
    [Theory]
    [InlineData("List<>")]
    [InlineData("System.Collections.Generic.Dictionary<,>")]
    [InlineData("System.Func<,,>")]
    [InlineData("a<,>b")]
    public void GenericTypeNamesReadAsOneSymbol(string text) =>
        Assert.Equal(new Symbol(text), Assert.Single(Parser.ParseAll(text)));

    [Fact]
    public void UnquoteAfterLessThanIsUnchanged() => Assert.Equal("(< ,x)", Parser.ParseAll("(<,x)")[0].ToSyntax());

    [Theory]
    [InlineData("(reflect System.Collections.Generic.List<> :instance)")]
    [InlineData("(reflect System.Collections.Generic.Dictionary<,> :instance)")]
    [InlineData("(reflect System.Net.Mail.MailAddress)")] // in a framework library that nothing here has loaded
    public void TheTypeIsFound(string source)
    {
        using var own = new Evaluator();
        own.Eval(Parser.ParseAll(source)[0]);
    }
}
