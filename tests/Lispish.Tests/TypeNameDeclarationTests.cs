namespace Lispish.Tests;

/// <summary>The names of declared types: in their own declarations, and through <c>require</c>.</summary>
public sealed class TypeNameDeclarationTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("typenames").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Run(string source, params (string Name, string Text)[] files)
    {
        foreach (var (name, text) in files) File.WriteAllText(Path.Combine(_folder, name), text);
        var path = Path.Combine(_folder, "main.lsp");
        File.WriteAllText(path, source);
        using var evaluator = new Evaluator();
        return evaluator.EvalFile(path).ToSyntax();
    }

    [Theory]
    [InlineData("(defunion Tree<A> (leaf) (node (left :type (Tree A)) (v :type A))) (defn f [(t :type (Tree Int32))] 1) (f (node (node (leaf) 1) 2))")]
    [InlineData("(defunion T<A> (T (next :type (or (T A) nil)))) (defn f [(t :type (T Int32))] 1) (f (T (T nil)))")]
    public void AGenericUnionsFieldsNameItApplied(string source) => Assert.Equal("1", Run(source));

    [Fact]
    public void UnionsMayNameEachOther() => Assert.Equal("1", Run("""
        (defunion A (a1 (b :type B)) (a0))
        (defunion B<X> (b1 (a :type A) (x :type X)) (b0))
        (match (a1 (b1 (a1 (b0)) 1)) (a1 b) 1 (a0) 0)
        """));

    [Fact]
    public void AFieldIsStillChecked() => Assert.Throws<EvalException>(() => Run("""
        (defunion A (a1 (b :type B)) (a0))
        (defunion B (b0))
        (a1 (a0))
        """));

    [Theory]
    [InlineData("(require lispish.results :refer (Result Ok)) (defn f [(x :type Result)] 1) (f (Ok 2))")]
    [InlineData("(require lispish.results :refer (Result Ok)) (defn f [(x :type (Result Integer))] 1) (f (Ok 2))")]
    [InlineData("(require lispish.results :as r) (defn f [(x :type r/Result)] 1) (f (r/Ok 2))")]
    public void AUnionsNameIsReferredLikeAnyOther(string source) => Assert.Equal("1", Run(source));

    private const string Shapes = """
        (module shapes (export Shape Circle Circle? Point Point?))
        (defunion Shape (Circle r) (Square side))
        (defrecord Point [x])
        """;

    [Theory]
    [InlineData("(require \"shapes.lsp\" :refer (Shape Circle Point)) (defn f [(x :type Shape) (p :type Point)] 1) (f (Circle 1) (Point 2))")]
    [InlineData("(require \"again.lsp\" :refer (Shape Circle Point)) (defn f [(x :type Shape) (p :type Point)] 1) (f (Circle 1) (Point 2))")]
    [InlineData("(require \"again.lsp\" :as a) (defn f [(x :type a/Shape) (p :type a/Point)] 1) (f (a/Circle 1) (a/Point 2))")]
    public void ItGoesThroughAModuleThatExportsItAgain(string source) => Assert.Equal("1", Run(source,
        ("shapes.lsp", Shapes),
        ("again.lsp", "(module again (export Shape Circle Point)) (require \"shapes.lsp\" :refer (Shape Circle Point))")));

    [Fact]
    public void AReferredUnionRefusesWhatIsNoneOfItsCases() => Assert.Throws<EvalException>(() =>
        Run("(require \"shapes.lsp\" :refer (Shape)) (defn f [(x :type Shape)] 1) (f 2)", ("shapes.lsp", Shapes)));

    [Fact]
    public void ALoneCaseNamedAsItsUnionCanBeAFieldsType() => Assert.Equal("1", Run(
        "(defunion Box (Box v)) (defrecord Crate [(b :type Box)]) (Crate (Box 1)) 1"));

    [Fact]
    public void ANearerTypeOfTheNameIsWhatItMeans() => Assert.Equal("1", Run(
        "(require lispish.results :refer (Result)) (require \"mine.lsp\" :as m) (m/f)",
        ("mine.lsp", "(module mine (export f)) (defclass Result (property X int)) (defn f [] ((fn [(r :type Result)] 1) (new Result)))")));
}
