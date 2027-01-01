using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of the name of a flow that is written inside another form.</summary>
public sealed class NestedFlowNameTests
{
    [Theory]
    [InlineData("(def g (flow x (a (flow/source (list 1))) (b (flow/sink println) :in a)))\n(println g x)")]
    [InlineData("(println (flow x (a (flow/source (list 1))) (b (flow/sink println) :in a)))\n(println x)")]
    [InlineData("(def g (pipeline x (flow/source (list 1)) (flow/sink println)))\n(println g x)")]
    [InlineData("(defn make [] (flow x (a (flow/source (list 1))) (b (flow/sink println) :in a)))\n(make)")]
    public void The_name_is_defined(string source) =>
        Assert.DoesNotContain(Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source), f => f.Severity <= 2 || f.Code == "unused");
}
