using System.Diagnostics;
using System.Text.RegularExpressions;
using Lispish;
using Lispish.Web;

/// <summary>
/// What a request costs the server of benchmarks/web-app. The server is this process and the load is ab, so that the
/// allocation and CPU time are the server's alone. A request for a route there is none of is what ASP.NET Core costs
/// with no Lispish in it.
/// </summary>
internal static class Web
{
    public static async Task Measure(int requests, int concurrency, string? only)
    {
        using var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalFile(Path.Combine(Programs.Folder, "..", "web-app", "app.lsp"));
        await using var server = await LispishWeb.Start(evaluator);
        var url = server.Addresses.First();

        foreach (var path in only is null ? ["/none", "/hello/Ada", "/todos/50", "/summary"] : new[] { only })
        {
            await Load(url + path, requests, concurrency); // warms what is measured
            await Task.Delay(500);
            var bytes = GC.GetTotalAllocatedBytes(precise: true);
            var cpu = System.Environment.CpuUsage.TotalTime;
            var collections = GC.CollectionCount(0);
            var rate = await Load(url + path, requests, concurrency);
            Console.WriteLine(
                $"{path,-12} alloc {(GC.GetTotalAllocatedBytes(precise: true) - bytes) / (double)requests,9:F0} B/request  " +
                $"cpu {(System.Environment.CpuUsage.TotalTime - cpu).TotalMicroseconds / requests,7:F1} us/request  " +
                $"{rate,8:F0} requests/s  gen0 {GC.CollectionCount(0) - collections}");
        }
    }

    /// <summary>Where the time goes from the start of a web program to its first answer.</summary>
    public static async Task Startup()
    {
        var time = Stopwatch.StartNew();
        var jit = System.Runtime.JitInfo.GetCompilationTime();
        var bytes = GC.GetTotalAllocatedBytes();
        void Step(string name)
        {
            var (at, compiled, allocated) =
                (time.Elapsed, System.Runtime.JitInfo.GetCompilationTime(), GC.GetTotalAllocatedBytes(precise: true));
            Console.WriteLine($"{name,-24} {at.TotalMilliseconds,8:F1} ms  jit {(compiled - jit).TotalMilliseconds,7:F1} ms  " +
                              $"alloc {(allocated - bytes) / 1024,7} KB");
            (jit, bytes) = (compiled, allocated);
            time.Restart();
        }

        using var evaluator = LispishWeb.NewEvaluator();
        Step("web evaluator");
        evaluator.EvalFile(Path.Combine(Programs.Folder, "..", "web-app", "app.lsp"));
        Step("evaluate app.lsp");
        await using var server = await LispishWeb.Start(evaluator);
        Step("start the server");
        using var client = new HttpClient();
        await client.GetStringAsync(server.Addresses.First() + "/hello/Ada");
        Step("first request");
        await client.GetStringAsync(server.Addresses.First() + "/summary");
        Step("first of another route");
    }

    private static async Task<double> Load(string url, int requests, int concurrency)
    {
        using var ab = Process.Start(new ProcessStartInfo("ab", ["-q", "-k", "-n", $"{requests}", "-c", $"{concurrency}", url])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        var output = await ab.StandardOutput.ReadToEndAsync();
        await ab.WaitForExitAsync();
        var rate = Regex.Match(output, @"Requests per second:\s+([\d.]+)");
        if (ab.ExitCode != 0 || !rate.Success) throw new InvalidOperationException("ab failed: " + output);
        return double.Parse(rate.Groups[1].Value);
    }
}
