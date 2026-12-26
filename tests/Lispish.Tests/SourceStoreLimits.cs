using System.Runtime.CompilerServices;

namespace Lispish.Tests;

// Tests run side by side, and another's text must not push out what one is about to show.
internal static class SourceStoreLimits
{
    private static readonly (int, int) Raised = (1_000_000, 500_000_000);

    [ModuleInitializer]
    public static void Raise() => SourceStore.Limits = Raised;

    /// <summary>The limits that a program has, for a test that runs alone to drop text by.</summary>
    public static IDisposable AsShipped()
    {
        SourceStore.Limits = (SourceStore.MaxEntries, SourceStore.MaxEntryChars);
        return new Restore();
    }

    private sealed class Restore : IDisposable
    {
        public void Dispose() => Raise();
    }
}
