using System.Runtime.CompilerServices;

namespace Lispish.Tests;

/// <summary>What is passed straight to System.Text.Json, and what it reads back.</summary>
public class JsonPassedTests
{
    private const string Types = """
        (defrecord car [(a :type Integer)])
        (defunion size (big (n :type Integer)) (none))
        (defunion Tree<A> (leaf) (branch (v :type A)))
        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator { DefaultAssemblyLoadContext = AssemblyLoadContextKind.Collectible };
        return evaluator.EvalAll(Types + source).ToSyntax();
    }

    [Theory]
    [InlineData("(car 99999999999999999999)", """{"A":99999999999999999999}""")]
    [InlineData("(list (car 99999999999999999999))", """[{"A":99999999999999999999}]""")]
    [InlineData("{:k (car 99999999999999999999)}", """{"k":{"A":99999999999999999999}}""")]
    [InlineData("(big 99999999999999999999)", """{"$type":"big","N":99999999999999999999}""")]
    [InlineData("(big 1)", """{"$type":"big","N":1}""")]
    [InlineData("[(big 1)]", """[{"$type":"big","N":1}]""")]
    [InlineData("(car 99999999999999999999) System.Text.Json.JsonSerializerOptions:Web", """{"a":99999999999999999999}""")]
    public void WhatIsPassedStraightToSerializeIsWrittenInFull(string value, string json) => Assert.Equal(
        new StringValue(json).ToSyntax(), Eval($"(System.Text.Json.JsonSerializer:Serialize {value})"));

    [Theory]
    [InlineData("car[]", """[{"A":1}]""", "(= (car 1) (first x))")]
    [InlineData("Tree<Integer>", """{"$type":"branch","V":1}""", "(= (branch 1) x)")]
    [InlineData("System.Collections.Generic.List<Tree<car>>", """[{"$type":"leaf"}]""", "(= (leaf) (first x))")]
    public void ATypeArgumentCanBeAnArrayOrAGenericUnion(string type, string json, string check) => Assert.Equal("true", Eval(
        $"(def x (System.Text.Json.JsonSerializer:Deserialize<{type}> {new StringValue(json).ToSyntax()})) {check}"));

    [Theory]
    [InlineData("1 abc")]
    [InlineData("1,2")]
    [InlineData("1}")]
    public void ANumberThatIsAKeyIsTheWholeKey(string key)
    {
        var json = new StringValue("{\"M\":{\"" + key + "\":\"a\"}}").ToSyntax();
        var e = Assert.Throws<EvalException>(() => Eval(
            $"(defrecord r [(m :type (Map Integer String))]) (System.Text.Json.JsonSerializer:Deserialize<r> {json})"));
        Assert.Contains("r: m is (Map Integer String), and the JSON holds something else", e.Message);
    }

    [Fact]
    public void BadJsonInAFieldSaysWhereItIs()
    {
        var e = Assert.Throws<EvalException>(() => Eval(
            "(defrecord r [(x :type (List Integer))]) (System.Text.Json.JsonSerializer:Deserialize<r> \"{\\\"X\\\":\\n [1, }\")"));
        Assert.Contains("'}' is an invalid start of a value. Path: $.X | LineNumber: 1", e.Message);
    }

    [Fact]
    public void ARecordThatIsATypeArgumentIsNamedWithoutItsNumber()
    {
        var e = Assert.Throws<EvalException>(() => Eval("(typeof System.Collections.Generic.Dictionary<car,car,car>)"));
        Assert.Contains("Dictionary<car,car,car>", e.Message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference UseJsonAndDispose()
    {
        var evaluator = new Evaluator { DefaultAssemblyLoadContext = AssemblyLoadContextKind.Collectible };
        evaluator.EvalAll(Types + "(System.Text.Json.JsonSerializer:Serialize (cast object (car 1)))");
        evaluator.Dispose();
        return new WeakReference(evaluator);
    }

    [Fact]
    public void ADisposedEvaluatorIsNotKeptByWhatJsonKnowsOfItsRecords()
    {
        var evaluator = UseJsonAndDispose();
        for (var i = 0; i < 100 && evaluator.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(evaluator.IsAlive);
    }
}
