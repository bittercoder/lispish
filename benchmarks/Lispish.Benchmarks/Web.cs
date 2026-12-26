using System.Diagnostics;
using System.Text.RegularExpressions;
using Lispish;
using Lispish.Web;

/// <summary>
/// Measures the cost of requests to benchmarks/web-app. This process runs only the server, and ab sends the load, so the
/// allocation and CPU figures leave out the client. No route matches /none, so its figures are ASP.NET Core's without any
/// Lispish.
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
            await Load(url + path, requests, concurrency, path == "/none"); // warm-up, so that tiered JIT is not measured
            await Task.Delay(500);
            var bytes = GC.GetTotalAllocatedBytes(precise: true);
            var cpu = System.Environment.CpuUsage.TotalTime;
            var collections = GC.CollectionCount(0);
            var rate = await Load(url + path, requests, concurrency, path == "/none");
            Console.WriteLine(
                $"{path,-12} alloc {(GC.GetTotalAllocatedBytes(precise: true) - bytes) / (double)requests,9:F0} B/request  " +
                $"cpu {(System.Environment.CpuUsage.TotalTime - cpu).TotalMicroseconds / requests,7:F1} us/request  " +
                $"{rate,8:F0} requests/s  gen0 {GC.CollectionCount(0) - collections}");
        }
    }

    /// <summary>Prints the time, JIT time and allocation of each step of starting a web program and its first two requests.</summary>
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

    private static async Task<double> Load(string url, int requests, int concurrency, bool notFound)
    {
        using var ab = Process.Start(new ProcessStartInfo("ab", ["-q", "-k", "-n", $"{requests}", "-c", $"{concurrency}", url])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        // Both pipes are read at once, because ab blocks when either fills.
        var reading = ab.StandardOutput.ReadToEndAsync();
        var complaining = ab.StandardError.ReadToEndAsync();
        await ab.WaitForExitAsync();
        var (output, errors) = (await reading, await complaining);
        var rate = Regex.Match(output, @"Requests per second:\s+([\d.]+)");
        // ab exits with 0 when the server answers with errors, and leaves out the Non-2xx line when there are none.
        var refused = !notFound && (output.Contains("Non-2xx responses") || !Regex.IsMatch(output, @"Failed requests:\s+0\b"));
        if (ab.ExitCode != 0 || !rate.Success || refused)
            throw new InvalidOperationException($"ab failed for {url}:\n{output}\n{errors}");
        return double.Parse(rate.Groups[1].Value);
    }
}
