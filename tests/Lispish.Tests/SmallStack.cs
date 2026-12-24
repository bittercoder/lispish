using System.Runtime.ExceptionServices;

namespace Lispish.Tests;

/// <summary>
/// Runs a test of code that is too deep for the stack on a thread of its own with a known, small stack. How deep a test's
/// own thread can go depends on which thread the runner gave it, and on some it is deep enough for the code to succeed.
/// </summary>
internal static class SmallStack
{
    public static void Run(Action test)
    {
        ExceptionDispatchInfo? failed = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception error) { failed = ExceptionDispatchInfo.Capture(error); }
        }, maxStackSize: 1024 * 1024);
        thread.Start();
        thread.Join();
        failed?.Throw();
    }
}
