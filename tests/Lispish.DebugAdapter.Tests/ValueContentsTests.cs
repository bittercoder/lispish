using System.Text.Json.Nodes;

namespace Lispish.DebugAdapter.Tests;

// What the Variables view finds inside a value.
public sealed partial class AdapterTests
{
    private Dictionary<string, string> Inside(string definition)
    {
        var path = Program($"{definition}\n(println \"here\")\n");
        Start(path, null, (path, [definition.Split('\n').Length + 1]));
        _client.Event("stopped");

        var reference = Reply("evaluate", new JsonObject { ["expression"] = "x", ["frameId"] = Top()["id"]!.GetValue<int>() })
            ["variablesReference"]!.GetValue<int>();
        if (reference == 0) return [];
        return Reply("variables", new JsonObject { ["variablesReference"] = reference })["variables"]!.AsArray()
            .ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());

        JsonNode Reply(string command, JsonObject arguments) => _client.Request(command, arguments)["body"]!;
    }

    [Theory]
    [InlineData("(defrecord point [x y])\n(def x (point 1 2))", ":x=1 :y=2")]
    [InlineData("(def x (map inc [1 2]))\n(vec x)", "[0]=2 [1]=3")]
    [InlineData("(def x (cons 0 (list 1)))", "[0]=0 [1]=1")]
    [InlineData("(def x (mutable-dict (\"a\" 1)))", "\"a\"=1")]
    [InlineData("(def x (mutable-set 7))", "[0]=7")]
    [InlineData("(def x (new System.Collections.Generic.List<System.Int32> [5 6]))", "[0]=5 [1]=6")]
    [InlineData("(def x (new System.Collections.Generic.Queue<System.Int32> [5 6]))", "[0]=5 [1]=6")]
    public void WhatIsInAValueCanBeOpened(string definition, string expected) =>
        Assert.Equal(expected, string.Join(' ', Inside(definition).Select(part => $"{part.Key}={part.Value}")));

    [Fact]
    public void OpeningASequenceDoesNotProduceMoreOfIt()
    {
        var parts = Inside("(def x (map (fn [n] (println \"forced\" n) n) (range)))");

        Assert.Empty(parts);
        Assert.DoesNotContain(_client.Output(), line => line.Contains("forced"));
    }

    [Fact]
    public void ALongDotNetCollectionIsCutShort()
    {
        var parts = Inside("(def x (.ToArray (new System.Collections.Generic.List<System.Int32> (vec (range 20000)))))");

        Assert.Equal(10_001, parts.Count);
        Assert.Equal("\"<more not shown>\"", parts["..."]);
    }

    [Fact]
    public void ASequenceThatGoesOnForEverIsCutShort()
    {
        var parts = Inside("(def x (lazy-seq (cons 1 x)))\n(first (rest x))");

        Assert.Equal(10_001, parts.Count);
        Assert.Equal("\"<more not shown>\"", parts["..."]);
    }
}
