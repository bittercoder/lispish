namespace Lispish.Tests;

/// <summary>Type arguments that name the program's own records and unions.</summary>
[TestClass(DisableParallelization = true)]
public sealed class TypeArgumentTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private const string Shapes = """
        (module shapes (export car size Tree))
        (defrecord car [(make :type String)])
        (defunion size (big (n :type Integer)) (none))
        (defunion Tree<A> (leaf) (node (v :type A)))
        """;

    private (int Code, string Log, string Errors) Run(string require, string type, string json = "[]")
    {
        _folder.Write("shapes.lsp", Shapes);
        _folder.Write("main.lsp", $"""
            (import System.Text.Json.JsonSerializer)
            (import (System.Collections.Generic List Dictionary))
            {require}
            (.Append log (str (.Name (.GetType (JsonSerializer:Deserialize<{type}> {new StringValue(json).ToSyntax()})))))
            """);
        return _folder.Run("main.lsp");
    }

    [Theory]
    [InlineData("(require \"shapes.lsp\" :refer (car))", "List<car>")]
    [InlineData("(require \"shapes.lsp\" :refer (size))", "List<size>")]
    [InlineData("(require \"shapes.lsp\" :refer (Tree))", "List<Tree<Integer>>")]
    [InlineData("(require \"shapes.lsp\" :as s)", "List<s/car>")]
    [InlineData("(require \"shapes.lsp\" :as s)", "List<s/size>")]
    [InlineData("(require \"shapes.lsp\" :as s)", "List<s/Tree<List<s/car>>>")]
    [InlineData("(require \"shapes.lsp\" :refer (Tree))", "List<Tree<List<Integer>>>")]
    [InlineData("(require \"shapes.lsp\" :refer (Tree))", "List<Tree<Map<String,List<Tree<Integer>>>>>")]
    public void AnotherModulesTypeCanBeATypeArgument(string require, string type)
    {
        var (code, log, errors) = Run(require, type);
        Assert.Equal("", errors);
        Assert.Equal((0, "List`1"), (code, log));
    }

    [Theory]
    [InlineData("Tree<List<Nothing-Known>>")]
    [InlineData("Tree<Integer,Integer>")]
    public void ATypeArgumentThatNamesNoTypeIsRefused(string type)
    {
        var (code, _, errors) = Run("(require \"shapes.lsp\" :refer (Tree))", type);
        Assert.Equal(1, code);
        Assert.Contains("no type is named", errors);
    }

    [Theory]
    [InlineData("(Map a/Order Integer)", "(Map b/Order Integer)", "(or (Map a/Order Integer) (Map b/Order Integer))")]
    [InlineData("(Map String a/Order)", "(Map String b/Order)", "(or (Map String a/Order) (Map String b/Order))")]
    public void TypesOfOneNameAreToldApartInsideOthers(string one, string other, string written)
    {
        _folder.Write("a.lsp", "(module a (export Order)) (defrecord Order [(x :type Integer)])");
        _folder.Write("b.lsp", "(module b (export Order)) (defrecord Order [(y :type Integer)])");
        _folder.Write("main.lsp", $"""
            (require "a.lsp" :as a)
            (require "b.lsp" :as b)
            (defn g [(s :type String)] s)
            (defn f [(c :type Boolean) (x :type {one}) (y :type {other})] (g (if c x y)))
            """);
        var said = new StringWriter();
        Check.Run(Path.Combine(_folder.Path, "main.lsp"), said, said);
        Assert.Contains(written, said.ToString());
    }
}
