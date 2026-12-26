namespace Lispish.Tests;

internal static class Allocations
{
    /// <summary>What running the action allocates on this thread, once it has been run before.</summary>
    public static long Of(Action action)
    {
        // Warm up: JIT, static initialization and what is kept once it is found must not count.
        for (var i = 0; i < 100; i++) action();

        // The least of several measurements: in a busy process one can count more than the action allocated, and what
        // the action does allocate is in every one.
        var least = long.MaxValue;
        for (var i = 0; i < 20; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            action();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }
}
