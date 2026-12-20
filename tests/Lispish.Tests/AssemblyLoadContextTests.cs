using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Lispish.Tests;

/// <summary>
/// The .NET types an evaluator makes are loaded in a collectible context of its own, so that they go when it is
/// disposed, unless the default context is asked for.
/// </summary>
[Collection(RunsAloneCollection.Name)]
public class AssemblyLoadContextTests
{
    // Each makes a type, uses it enough that the caches see it, and gives it.
    [Theory]
    [InlineData("(defclass Plain (property X int)) (.X (new Plain)) (typeof Plain)")]
    [InlineData("(defclass Calc (static Add ((a int) (b int)) int (+ a b))) (Calc:Add 2 3) (Calc:Add 4 5) (typeof Calc)")]
    [InlineData("(defclass Box (:extends System.Object (ToString (this) \"box\"))) (.ToString (new Box)) (typeof Box)")]
    [InlineData("(definterface IShape (Area (this) int)) (typeof IShape)")]
#if NET11_0_OR_GREATER
    [InlineData("(defunion either System.String System.Int32) (typeof either)")]
#endif
    [InlineData("(defexception Oops ()) (try (raise-error \"no\") (catch Oops e 1) (catch System.Exception e 2)) (typeof Oops)")]
    [InlineData("(define o (reify (:implements System.IDisposable (Dispose (this) nil)))) (.Dispose o) (.GetType o)")]
    [InlineData("(defclass Item (property X int)) (define items (System.Linq.Enumerable:ToList (list (new Item)))) (.Count items) (typeof Item)")]
    public void TheTypesOfADisposedEvaluatorAreUnloaded(string code)
    {
        var type = MakeAndDispose(code);
        for (var i = 0; i < 10 && type.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(type.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference MakeAndDispose(string code)
    {
        using var evaluator = new Evaluator();
        var type = (Type)((DotNetObject)evaluator.EvalAll(code)).Value!;
        Assert.True(type.IsCollectible);
        return new WeakReference(type);
    }

    private static Type TypeOf(Evaluator evaluator, string code) => (Type)((DotNetObject)evaluator.EvalAll(code)).Value!;

    [Fact]
    public void TheEvaluatorCanUseTheDefaultContextForAllItsTypes()
    {
        using var evaluator = new Evaluator { DefaultAssemblyLoadContext = AssemblyLoadContextKind.Default };
        var type = TypeOf(evaluator, "(defclass Kept (property X int)) (typeof Kept)");
        Assert.False(type.IsCollectible);
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(type.Assembly));
    }

    [Theory]
    [InlineData("(defclass Kept (:assembly-load-context :default) (property X int)) (typeof Kept)", false)]
    [InlineData("(definterface IKept (:assembly-load-context :default) (Area (this) int)) (typeof IKept)", false)]
    [InlineData("(defclass Gone (:assembly-load-context :collectible) (property X int)) (typeof Gone)", true)]
    public void AFormCanSayWhichContext(string code, bool collectible)
    {
        using var evaluator = new Evaluator();
        Assert.Equal(collectible, TypeOf(evaluator, code).IsCollectible);
    }

    [Theory]
    [InlineData("(defclass Kept (:assembly-load-context :default) (:extends Base))")]
    [InlineData("(defclass Kept (:assembly-load-context :default) (property B Base))")]
    public void ATypeInTheDefaultContextCannotUseACollectibleOne(string code)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defclass Base)");
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(code));
        Assert.Contains("default assembly load context", error.Message);
        Assert.Contains("Base", error.Message);
    }

    [Fact]
    public void AnUnknownContextIsAnError()
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(
            () => evaluator.EvalAll("(defclass Kept (:assembly-load-context :other))"));
        Assert.Contains(":collectible or :default", error.Message);
    }
}
