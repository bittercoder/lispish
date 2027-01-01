using Lispish.LanguageServer;

namespace Lispish.Tests;

public class CheckCatchAndNewTests
{
    private static List<Finding> Found(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)];

    [Theory]
    [InlineData("(try 1 (catch String e 2))", "String is not a type of exception")]
    [InlineData("(try 1 (catch (System.Exception :Nope 1) e 2))", "System.Exception has no Nope")]
    [InlineData("(try 1 (catch (System.Exception \"x\" 1) e 2))", "this is not a keyword")]
    [InlineData("(try 1 (catch (System.Exception :Message) e 2))", "this is not a pattern")]
    [InlineData("(try 1 (catch (or System.Exception \"x\") e 2))", "this is not a pattern")]
    [InlineData("(try 1 (catch Nope e 2))", "Nope")]
    public void A_catch_pattern_that_cannot_match_is_reported(string code, string says) =>
        Assert.Contains(says, Assert.Single(Found(code)).Message);

    [Fact]
    public void Every_alternative_of_an_or_is_reported() =>
        Assert.Equal(2, Found("(try 1 (catch (or Nope String) e 2))").Count);

    [Theory]
    [InlineData("(try 1 (catch System.Exception e 2))")]
    [InlineData("(try 1 (catch (System.ArgumentException :ParamName \"x\" :Message \"m\") e 2))")]
    [InlineData("(defexception Timer []) (try 1 (catch Timer e 2))")]
    public void A_catch_pattern_that_may_match_is_not_reported(string code) => Assert.Empty(Found(code));

    [Theory]
    [InlineData("(new Boolean)", "false")]
    [InlineData("(new String \\a 3)", "\"aaa\"")]
    [InlineData("(.Year (new DateTime 2020 1 1))", "2020")]
    public void New_takes_the_names_that_cast_takes(string code, string value)
    {
        var evaluator = new Evaluator();

        Assert.Equal(value, evaluator.Eval(Parser.Parse(code)).ToSyntax());
        Assert.Empty(Found(code));
    }
}
