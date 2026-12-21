using Lispish;

namespace Lispish.Tests;

/// <summary>type-name? says whether a symbol or string names a type, so that a macro can tell a type from a variable.</summary>
public class TypeNameTests
{
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(type-name? 'int)", "true")]
    [InlineData("(type-name? 'string)", "true")]
    [InlineData("(type-name? 'void)", "true")]
    [InlineData("(type-name? 'System.String)", "true")]
    [InlineData("(type-name? \"System.Guid\")", "true")]
    [InlineData("(type-name? 'System.Collections.Generic.List<int>)", "true")]
    [InlineData("(type-name? 'banana)", "false")]
    [InlineData("(type-name? 'x)", "false")]
    [InlineData("(type-name? 1)", "false")]
    [InlineData("(type-name? '(a b))", "false")]
    public void NamesATypeOrNot(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void ARecordOrClassDefinedHereIsAType() =>
        Assert.Equal("true", Eval("(defclass Thing (property Id int)) (type-name? 'Thing)"));
}
