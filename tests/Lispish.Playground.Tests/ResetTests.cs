namespace Lispish.Playground.Tests;

public class ResetTests
{
    public static class Counter
    {
        public static int Ticks;

        public static void Tick() => Interlocked.Increment(ref Ticks);
    }

    [Fact]
    public async Task ResetEndsWhatWasLeftRunning()
    {
        var session = new PlaygroundSession(_ => { });
        await session.RunAsync("""
            (define-async (ticking)
              (Lispish.Playground.Tests.ResetTests+Counter:Tick)
              (delay-async 5)
              (await (ticking)))
            (spawn ticking)
            """);
        var deadline = System.Environment.TickCount64 + 3000;
        while (Volatile.Read(ref Counter.Ticks) < 5 && System.Environment.TickCount64 < deadline) await Task.Delay(5, TestContext.Current.CancellationToken);

        Assert.True(Counter.Ticks >= 5, $"ticked {Counter.Ticks} times");
        session.Reset();
        await Task.Delay(50, TestContext.Current.CancellationToken); // for one that was already running to end
        var after = Volatile.Read(ref Counter.Ticks);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal(after, Volatile.Read(ref Counter.Ticks));
    }
}
