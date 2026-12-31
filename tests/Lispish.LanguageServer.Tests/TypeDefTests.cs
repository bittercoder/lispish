using System.Text.RegularExpressions;
using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

/// <summary>A <c>TypeDef</c> is the same whether it is read from forms or made as they run.</summary>
public sealed class TypeDefTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("typedef").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Library = """
        (module shapes (export Shape Circle Square Shape? Circle? Square? Point Point? Tree Leaf Node Leaf? Node? Id))
        (defunion Shape (Circle r) (Square (side :type Double)))
        (defrecord Point [(x :type Integer) (y :type (or Integer nil))])
        (defunion Tree<A> (Leaf) (Node (left :type (Tree A)) (v :type A) (shape :type Shape) (at :type Point)))
        (defunion Id (IdA (b :type (Tree Int32))) (IdB))
        """;

    private const string Again = """
        (module again (export Shape Tree Circle Circle? Point Point?))
        (require "shapes.lsp" :refer (Shape Tree Circle Circle? Point Point?))
        """;

    private (string[] Names, Server Server, Evaluator Evaluator, string Uri) Both(string main, params (string Name, string Text)[] others)
    {
        foreach (var (name, text) in others) File.WriteAllText(Path.Combine(_folder, name), text);
        var path = Path.Combine(_folder, "main.lsp");
        File.WriteAllText(path, main);
        var evaluator = new Evaluator();
        evaluator.EvalFile(path);
        var server = Server.ForCheck(() => new Evaluator());
        server.Folder(_folder);
        server.Check(path);
        var uri = new Uri(path).AbsoluteUri;
        return ([.. server.DeclarationsOf(uri)!.Keys], server, evaluator, uri);
    }

    private void Same(string main, string[] expected, params (string Name, string Text)[] others)
    {
        var (names, server, evaluator, uri) = Both(main, others);
        using var _ = evaluator;
        foreach (var name in expected) Assert.Contains(name, names);
        foreach (var name in expected)
            Assert.Equal(server.DeclarationsOf(uri)![name].ToString(), evaluator.DeclarationNamed(name)?.ToString());
    }

    [Fact]
    public void InOneFile() => Same("""
        (defunion Shape (Circle r) (Square (side :type Double)))
        (deftype Numbers (List Integer))
        (defunion Tagged<A> (Tag (v :type A)) (Bare))
        (deftype Words (Tagged String))
        (defrecord Point [(x :type Integer) y])
        (deftype Name (or String Keyword))
        (defunion Tree<A> (Leaf) (Node (left :type (Tree A)) (v :type A) (at :type Point) (name :type Name)))
        (defunion Expr (Lit (n :type Integer)) (Add (l :type Expr) (r :type Stmt)))
        (defunion Stmt (Do (e :type Expr)) (Skip))
        """, ["Shape", "Circle", "Point", "Name", "Tree", "Node", "Leaf", "Expr", "Stmt", "Do", "Words"]);

    [Fact]
    public void ThroughAs() => Same("""
        (require "shapes.lsp" :as s)
        """, ["s/Shape", "s/Circle", "s/Point", "s/Tree", "s/Node", "s/Id"], ("shapes.lsp", Library));

    [Fact]
    public void ThroughRefer() => Same("""
        (require "shapes.lsp" :refer (Shape Tree Circle? Point Point?))
        """, ["Shape", "Tree", "Circle", "Point"], ("shapes.lsp", Library));

    [Fact]
    public void ThroughAReExport() => Same("""
        (require "again.lsp" :as a)
        """, ["a/Shape", "a/Tree", "a/Circle", "a/Point"], ("shapes.lsp", Library), ("again.lsp", Again));

    [Fact]
    public void OfTheShippedUnions() => Same("""
        (require lispish.results :refer (Option Result Some Some? None None? Ok Ok? Failure Failure?))
        """, ["Option", "Result", "Some", "Failure"]);

    // Every defunion that is written out in a .lsp file or a test of this repository, each as a file of its own.
    [Fact]
    public void OfEveryUnionWrittenInTheRepository()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Lispish.slnx"))) root = root.Parent!;
        var compared = 0;
        var files = new[] { "src", "tests", "examples" }.SelectMany(d =>
            Directory.EnumerateFiles(Path.Combine(root.FullName, d), "*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".lsp") || f.EndsWith(".cs"))
                && !Regex.IsMatch(f, @"[\\/](bin|obj|core)[\\/]") && !f.EndsWith("TypeDefTests.cs"));
        foreach (var written in files.SelectMany(f => Unions(File.ReadAllText(f))).Distinct())
        {
            var path = Path.Combine(_folder, "main.lsp");
            File.WriteAllText(path, written);
            using var evaluator = new Evaluator();
            try
            {
                evaluator.EvalFile(path);
            }
            catch (Exception e) when (e is EvalException or ParseException)
            {
                // Refused, or written to need what is around it.
                continue;
            }

            var server = Server.ForCheck(() => new Evaluator());
            server.Check(path);
            foreach (var (name, declaration) in server.DeclarationsOf(new Uri(path).AbsoluteUri)!)
            {
                Assert.True(declaration.ToString() == evaluator.DeclarationNamed(name)?.ToString(),
                    $"{written}\nread: {declaration}\nran:  {evaluator.DeclarationNamed(name)}");
                compared++;
            }
        }

        Assert.True(compared > 40, $"only {compared} were compared");
    }

    private static IEnumerable<string> Unions(string text)
    {
        for (var at = text.IndexOf("(defunion ", StringComparison.Ordinal); at >= 0;
             at = text.IndexOf("(defunion ", at + 1, StringComparison.Ordinal))
            if (Parser.EndOfExpression(text, at) is { } end)
                yield return text[at..end];
    }
}
