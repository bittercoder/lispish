namespace Lispish.Web.Tests;

public sealed class ServeErrorTests
{
    [Theory]
    [InlineData("not a url")]
    [InlineData("localhost:5000")]
    [InlineData("http://localhost:5000;ftp://localhost:21")]
    public void Serve_refuses_what_is_not_a_url_at_the_string(string url)
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll($"(serve :urls \"{url}\")"));
        Assert.Equal($"serve: \"{url}\" is not a URL", error.Detail);
        Assert.Contains("(serve :urls \"http://localhost:5000\")", DiagnosticRenderer.Render(error));
    }
}
