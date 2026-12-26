using System.Diagnostics;
using System.Runtime;
using Lispish;

/// <summary>Where the time and the allocation of the first evaluator of a process go.</summary>
internal static class Startup
{
    public static void Measure()
    {
        var process = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        Console.WriteLine($"process start to main                  {process,8:F1} ms");

        Step("read, order and parse lib/core", () => _ = Core.Definitions);
        Step("first evaluator (core already parsed)", () => new Evaluator().Dispose());
        Step("second evaluator", () => new Evaluator().Dispose());
        for (var i = 0; i < 30; i++) new Evaluator().Dispose();
        Step("evaluator, warm", () => new Evaluator().Dispose());
        Step("parse lib/core again, warm", () =>
        {
            foreach (var file in Core.Files) Core.Read(file.Name, Source(file.Name));
        });
        Step("evaluator with no core, warm", () => new Evaluator([]).Dispose());
    }

    private static string Source(string name)
    {
        using var reader = new StreamReader(
            typeof(Evaluator).Assembly.GetManifestResourceStream($"Lispish.core.{name}.lsp")!);
        return reader.ReadToEnd();
    }

    private static void Step(string name, Action action)
    {
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var jit = JitInfo.GetCompilationTime(currentThread: true);
        var methods = JitInfo.GetCompiledMethodCount(currentThread: true);
        var time = Stopwatch.StartNew();
        action();
        time.Stop();
        Console.WriteLine(
            $"{name,-38} {time.Elapsed.TotalMilliseconds,8:F1} ms  jit {(JitInfo.GetCompilationTime(currentThread: true) - jit).TotalMilliseconds,7:F1} ms" +
            $"  methods {JitInfo.GetCompiledMethodCount(currentThread: true) - methods,5}  alloc {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024,7} KB");
    }
}
