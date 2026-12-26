using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Lispish.Extension.Tests;

public class ExtensionUnloadTests
{
    // Nothing that Lispish keeps for the whole process may hold on to what an extension gave a disposed evaluator, or an
    // extension loaded to be unloaded would never be.
    [Fact]
    public void AnExtensionsAssemblyIsCollectedOnceItsEvaluatorIsDisposed()
    {
        var loaded = UseAndDispose();

        // Tests that run beside this one look through every loaded assembly, and so may hold this one for a moment.
        for (var i = 0; loaded.IsAlive && i < 200; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(20);
        }

        Assert.False(loaded.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference UseAndDispose()
    {
        // This assembly again, loaded apart. Lispish itself is the one already loaded.
        var context = new AssemblyLoadContext("an extension", isCollectible: true);
        var assembly = context.LoadFromAssemblyPath(typeof(Greetings).Assembly.Location);
        var type = assembly.GetType(typeof(Greetings).FullName!)!;
        Assert.NotSame(typeof(Greetings), type);

        using (var evaluator = new Evaluator())
        {
            evaluator.Use((ILispishExtension)Activator.CreateInstance(type)!);
            evaluator.EvalAll("""
                (greet "Ada")
                (greet-all (list "a" "b"))
                (greeting-of "Ada")
                (def-twice width 21)
                (define-async (f) (await (greet-later "Ada")))
                (await (f))
                (define (again) (greet "Ada"))
                (again)
                """);
        }

        var weak = new WeakReference(context);
        context.Unload();
        return weak;
    }
}
