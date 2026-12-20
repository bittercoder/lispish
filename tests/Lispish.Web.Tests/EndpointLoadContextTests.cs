using Lispish.Web;

namespace Lispish.Web.Tests;

public class EndpointLoadContextTests
{
    private static bool IsCollectible(Evaluator evaluator, string name) =>
        ((Type)((DotNetObject)evaluator.EvalAll($"(typeof {name})")).Value!).IsCollectible;

    [Fact]
    public void EndpointsCanAskForTheDefaultContext()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.DefaultAssemblyLoadContext = AssemblyLoadContextKind.Collectible;
        evaluator.EvalAll("""
            (defendpoints ContextProbe (:assembly-load-context :default)
              (get "/assembly-load-context-probe" () string "none"))
            """);
        Assert.False(IsCollectible(evaluator, "ContextProbe"));
    }

    [Fact]
    public void EndpointsCannotBeCollectible()
    {
        using var evaluator = LispishWeb.NewEvaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("""
            (defendpoints ContextProbe (:assembly-load-context :collectible)
              (get "/assembly-load-context-probe" () string "none"))
            """));
        Assert.Contains("endpoints need the default assembly load context", error.Message);
    }
}
