namespace Lispish.Web.Tests;

/// <summary>A web form written wrongly is reported at the part of it that is wrong, not in web.lsp.</summary>
public sealed class WebFormErrorTests
{
    [Theory]
    [InlineData("(defendpoints E (gett \"/a\" [] string \"x\"))", "gett", "Did you mean get?")]
    [InlineData("(defendpoints E (get))", "(get)", "(get \"/todos\" [] string \"x\")")]
    [InlineData("(defendpoints E (get 5 [] string \"x\"))", "5", "a string")]
    [InlineData("(defendpoints E 5)", "5", "(verb route [parameter...] body...)")]
    [InlineData("(defendpoints E (get \"/a\"))", "(get \"/a\")", "parameter")]
    [InlineData("(defendpoints E (get \"/a\" x string \"s\"))", "x", "parameter")]
    [InlineData("(defendpoints E (get \"/a\" [] string))", "(get \"/a\" [] string)", "body")]
    [InlineData("(defendpoints E (get \"/a\" [] strin \"x\"))", "strin", "strin")]
    [InlineData("(defendpoints 5)", "5", "(defendpoints Todos")]
    [InlineData("(defendpoints E (:prefx \"/api\"))", ":prefx", "Did you mean :prefix?")]
    [InlineData("(service System.Text.StringBuilder :forever)", ":forever", ":singleton, :scoped")]
    [InlineData("(service 5)", "5", "(service Counter)")]
    [InlineData("(configure-services 5)", "5", "function")]
    [InlineData("(configure-app 5)", "5", "function")]
    [InlineData("(defendpoints E (get \"/a\" [] string \"x\") (get \"/a\" [] string \"y\"))", "\"/a\"", "GET /a is declared again")]
    [InlineData("(defendpoints E (get \"/a\" [] string (await (delay-async 1)) \"x\"))", "(await (delay-async 1))", "System.Threading.Tasks.Task<string>")]
    public void Underlines_the_part_at_fault(string source, string underlined, string says)
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var error = Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(source));
        var shown = DiagnosticRenderer.Render(error);

        var lines = shown.Split('\n');
        var caret = Array.FindIndex(lines, l => l.Contains('^'));
        Assert.True(caret > 0, shown);
        var from = lines[caret].IndexOf('^');
        var length = lines[caret].Skip(from).TakeWhile(c => c == '^').Count();
        // A second place may be marked between the line and its caret.
        var code = lines.Take(caret).Last(l => l.TrimStart().FirstOrDefault() is >= '0' and <= '9');
        Assert.True(underlined == code.Substring(from, length), shown);
        Assert.True(shown.Contains(says), shown);
        Assert.Contains("input:1:", shown);
        Assert.DoesNotContain("%", shown);
        Assert.DoesNotContain("endpoint-name", shown);
        Assert.DoesNotContain("defclass", shown);
    }

    [Fact]
    public void AListOfParametersIsAnErrorOfDefendpoints()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var error = Assert.ThrowsAny<EvalException>(
            () => evaluator.EvalAll("(defendpoints E (get \"/a\" (x) string \"x\"))"));

        Assert.StartsWith("defendpoints: names are bound in a vector", error.Message);
    }
}
