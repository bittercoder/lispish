using Lispish.Web;

namespace Lispish.Web.Tests;

/// <summary>The web forms are part of the language, so what a program defines does not change them.</summary>
public class CoreScopeTests
{
    [Fact]
    public async Task A_program_with_functions_of_the_languages_names_can_still_serve()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll("""
            (defn first [x] "mine")
            (defn second [x] "mine")
            (defn map [f x] "mine")
            (defn filter [f x] "mine")
            (defn append-all [x] "mine")
            (defn endpoint-name [verb route] "mine")
            (defn configure-services [f] "mine")
            (service System.Text.StringBuilder)
            (defendpoints Mine
              (get "/hello/{name}" [(name string)] string
                (System.String:Concat "Hello " name " " (first '()))))
            """);
        await using var server = await LispishWeb.Start(evaluator);
        using var client = new HttpClient { BaseAddress = server.BaseAddress };

        Assert.Equal("Hello you mine", await client.GetStringAsync("/hello/you", TestContext.Current.CancellationToken));
    }
}
