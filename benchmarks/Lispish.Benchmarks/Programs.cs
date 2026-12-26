using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using Lispish;

/// <summary>
/// Times the programs in benchmarks/programs, each of which defines (main). To profile one, or to count its GC pauses,
/// run it with --program.
/// </summary>
[MemoryDiagnoser]
public class ProgramBenchmarks
{
    private Evaluator _evaluator = null!;
    private SExprBase _main = null!;

    [ParamsSource(nameof(Names))] public string Program = "";

    public static IEnumerable<string> Names =>
        Directory.GetFiles(Programs.Folder, "*.lsp").Select(f => Path.GetFileNameWithoutExtension(f)).Order();

    [GlobalSetup]
    public void Setup() => (_evaluator, _main) = Programs.Load(Program);

    [Benchmark] public SExprBase Run() => _evaluator.Eval(_main);
}

internal static class Programs
{
    // Searched for upwards from the binary, because BenchmarkDotNet and a shell start in different folders.
    public static string Folder { get; } = Find();

    private static string Find()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (Directory.Exists(Path.Combine(at.FullName, "benchmarks", "programs")))
                return Path.Combine(at.FullName, "benchmarks", "programs");
        throw new InvalidOperationException("benchmarks/programs was not found above " + AppContext.BaseDirectory);
    }

    public static (Evaluator, SExprBase) Load(string name)
    {
        var evaluator = new Evaluator();
        evaluator.EvalFile(Path.Combine(Folder, name + ".lsp"));
        var main = Parser.Parse("(main)");
        evaluator.Eval(main);
        return (evaluator, main);
    }

    /// <summary>
    /// Warms a program up, runs it for the given number of seconds and prints the figures for one run. Allocation and
    /// collections are counted for the whole process, which includes work on other threads.
    /// </summary>
    public static void Measure(string name, double seconds)
    {
        var (evaluator, main) = Load(name);
        var warm = Stopwatch.StartNew();
        do evaluator.Eval(main);
        while (warm.Elapsed.TotalSeconds < 2);

        GC.Collect();
        var times = new List<double>();
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        var collections = GC.CollectionCount(0);
        var pause = GC.GetTotalPauseDuration();
        var cpu = System.Environment.CpuUsage.TotalTime;
        var all = Stopwatch.StartNew();
        do
        {
            var one = Stopwatch.StartNew();
            evaluator.Eval(main);
            times.Add(one.Elapsed.TotalMilliseconds);
        } while (all.Elapsed.TotalSeconds < seconds);

        var runs = times.Count;
        times.Sort();
        Console.WriteLine(
            $"{name,-16} runs {runs,6}  min {times[0],9:F2} ms  median {times[runs / 2],9:F2} ms  " +
            $"cpu {(System.Environment.CpuUsage.TotalTime - cpu).TotalMilliseconds / runs,9:F2} ms  " +
            $"alloc {(GC.GetTotalAllocatedBytes(precise: true) - bytes) / (double)runs / 1024,10:F0} KB  " +
            $"gen0 {(GC.CollectionCount(0) - collections) / (double)runs,6:F2}  " +
            $"gc pause {(GC.GetTotalPauseDuration() - pause).TotalMilliseconds / all.Elapsed.TotalMilliseconds,5:P1}");
    }
}
