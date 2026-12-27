using System.Text.Json.Nodes;

namespace Lispish.DebugAdapter.Tests;

public sealed partial class AdapterTests
{
    private const string Areas =
        "(defn area [r]\n  (* r r))\n(defn total [xs]\n  (let [areas (map area xs)\n        sum (reduce + 0 areas)]\n    (+ sum 0)))\n(println (total [1 2 3]))\n";

    private Dictionary<string, string> Locals(int frame = 0)
    {
        var id = _client.Request("stackTrace")["body"]!["stackFrames"]!.AsArray()[frame]!["id"]!.GetValue<int>();
        var scope = _client.Request("scopes", new JsonObject { ["frameId"] = id })["body"]!["scopes"]![0]!;
        var reply = _client.Request("variables",
            new JsonObject { ["variablesReference"] = scope["variablesReference"]!.GetValue<int>() });
        return reply["body"]!["variables"]!.AsArray()
            .ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());
    }

    private string Evaluated(string expression)
    {
        var id = Top()["id"]!.GetValue<int>();
        return _client.Request("evaluate", new JsonObject { ["expression"] = expression, ["frameId"] = id })
            ["body"]!["result"]!.GetValue<string>();
    }

    [Fact]
    public void ShowingALocalDoesNotReadALazySequence()
    {
        var path = Program(Areas);
        Start(path, null, (path, [6]));
        _client.Event("stopped");

        Assert.Equal("(1 4 9)", Locals()["areas"]);
    }

    [Fact]
    public void AnUnreadSequenceIsShownAsUnreadAndRunsNothing()
    {
        var path = Program(
            "(let [xs (map (fn [x] (println \"forced\" x) x) [1 2])\n      v [xs]]\n  (println \"here\"))\n");
        Start(path, null, (path, [3]));
        _client.Event("stopped");

        var locals = Locals();

        Assert.Equal("(...)", locals["xs"]);
        Assert.Equal("[(...)]", locals["v"]);
        Assert.Equal("(...)", Evaluated("xs"));
        Assert.DoesNotContain(_client.Output(), line => line.Contains("forced"));
    }

    [Fact]
    public void ASequenceThatIsBeingReadCanBeShownFromTheStopInside()
    {
        var path = Program(Areas);
        Start(path, null, (path, [2]));
        _client.Event("stopped");

        Assert.Equal("(...)", Locals(frame: 1)["areas"]);
    }

    [Fact]
    public void AnExpressionThatIsAskedForIsRunWithoutStoppingInIt()
    {
        var path = Program(Areas);
        Start(path, null, (path, [2, 4]));
        _client.Event("stopped");

        Assert.Equal("(16 25)", Evaluated("(map area [4 5])"));
        Assert.Empty(_client.Events("stopped"));
    }
}
