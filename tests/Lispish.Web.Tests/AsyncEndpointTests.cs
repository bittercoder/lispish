namespace Lispish.Web.Tests;

public class AsyncEndpointTests
{
    [Fact]
    public async Task EndpointsThatReturnTasksCanAwait()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll("""
            (define-async (greet name)
              (await (System.Threading.Tasks.Task:Delay 1))
              (System.String:Concat "Hello " name))
            (defendpoints AsyncEndpoints
              (get "/async/await/{name}" ((name string)) System.Threading.Tasks.Task<string>
                (System.String:Concat (await (greet name)) "!"))
              (get "/async/function/{name}" ((name string)) System.Threading.Tasks.Task<string>
                (greet name))
              (get "/async/result" () System.Threading.Tasks.Task<Microsoft.AspNetCore.Http.IResult>
                (await (System.Threading.Tasks.Task:Delay 1))
                (not-found))
              (delete "/async/nothing" () System.Threading.Tasks.Task
                (await (System.Threading.Tasks.Task:Delay 1))))
            """);
        await using var server = await LispishWeb.Start(evaluator);
        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal("Hello Ann!", await client.GetStringAsync("/async/await/Ann", cancel));
        Assert.Equal("Hello Bob", await client.GetStringAsync("/async/function/Bob", cancel));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.GetAsync("/async/result", cancel)).StatusCode);
        Assert.True((await client.DeleteAsync("/async/nothing", cancel)).IsSuccessStatusCode);
    }
}
