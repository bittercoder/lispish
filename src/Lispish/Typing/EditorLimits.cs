using System.Diagnostics;

namespace Lispish;

// How much an editor gives to a check that it runs while code is typed.
internal sealed class EditorLimits
{
    private const int Steps = 10_000;
    private const long Bytes = 20_000_000;
    private static readonly TimeSpan Time = TimeSpan.FromMilliseconds(100);

    [ThreadStatic] private static int t_reading;

    private readonly long _from = Stopwatch.GetTimestamp();
    private readonly long _allocated = GC.GetAllocatedBytesForCurrentThread();
    private int _left = Steps;

    public bool AllowsAnother() =>
        _left-- > 0 && Stopwatch.GetElapsedTime(_from) < Time && GC.GetAllocatedBytesForCurrentThread() - _allocated < Bytes;

    // Whether code is being judged as it is written, and not run.
    public static bool IsReading => t_reading > 0;

    // Some patterns take time that grows exponentially with the text.
    public static TimeSpan MatchTimeout => IsReading ? Time : System.Text.RegularExpressions.Regex.InfiniteMatchTimeout;

    public static Scope Reading()
    {
        t_reading++;
        return new Scope();
    }

    public readonly struct Scope : IDisposable
    {
        public void Dispose() => t_reading--;
    }
}
