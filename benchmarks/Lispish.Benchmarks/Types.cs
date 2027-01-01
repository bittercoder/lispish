using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Lispish;
using Lispish.LanguageServer;
using Lispish.LanguageServer.Tests;
using Environment = System.Environment;

/// <summary>
/// What types cost: a hot call of a function with typed parameters beside the same call without, and check and completion
/// in a file of many typed functions. Run with --types [functions].
/// </summary>
internal static class Types
{
    private const int Calls = 100_000;
    private const int Runs = 15;

    private const string Declarations = """
        (defrecord point [(x :type Int32) (y :type Int32)])
        (defunion shape (dot) (box (side :type Int32)))
        (def numbers (vec (range 1000)))
        """;

    // The parameter, and what it is given.
    private static readonly (string Name, string Parameter, string Argument)[] HotCalls =
    [
        ("untyped", "v", "7"),
        ("integer", "(v :type Integer)", "7"),
        ("alternatives", "(v :type (or String Integer nil))", "7"),
        ("record", "(v :type point)", "(point 1 2)"),
        ("union", "(v :type shape)", "(box 1)"),
        ("collection", "(v :type (Vector Integer))", "numbers"),
    ];

    public static void Measure(int functions)
    {
        foreach (var (name, parameter, argument) in HotCalls)
        {
            var evaluator = new Evaluator();
            foreach (var form in Parser.ParseAll($$"""
                {{Declarations}}
                (def given {{argument}})
                (defn f [{{parameter}}] 1)
                (defn hot [n v] (if (= n 0) 0 (do (f v) (hot (- n 1) v))))
                """))
                evaluator.Eval(form);
            var run = Parser.Parse($"(hot {Calls} given)");
            Report($"call {name}", () => evaluator.Eval(run), Calls, "ns/call", 1e6);
        }

        var source = Source(functions);
        var uri = new Uri(Path.Combine(Path.GetTempPath(), "types-benchmark.lsp")).AbsoluteUri;
        Report($"check {functions} functions", () =>
        {
            var found = Server.ForCheck(() => new Evaluator()).CheckText(uri, source);
            if (found.Any(f => f.Severity <= 2))
                throw new InvalidOperationException("The benchmark's source has a problem: " + found[0].Message);
        });

        Completion(functions, source, uri);
    }

    // Each calls the one before it, so that signatures are used.
    private static string Source(int functions)
    {
        var source = new StringBuilder(Declarations).Append("\n(defn f0 [(a :type Integer) (p :type point)] :returns Integer a)\n");
        for (var i = 1; i < functions; i++)
            source.Append($"(defn f{i} [(a :type Integer) (p :type point)] (let [b (+ a (:x p))] (f{i - 1} b p)))\n");
        return source.ToString();
    }

    // A completion just after an edit, as an editor asks for it, so the edited text has to be looked at first.
    private static void Completion(int functions, string source, string uri)
    {
        using var toServer = new QueueStream();
        using var fromServer = new QueueStream();
        var client = new JsonRpc(fromServer, toServer);
        var server = new Thread(() => new Server(new JsonRpc(toServer, fromServer)).Run()) { IsBackground = true };
        server.Start();
        var id = 0;

        void Send(string method, JsonObject parameters, int? request = null)
        {
            var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters };
            if (request is not null) message["id"] = request;
            client.Write(message);
        }

        JsonNode Ask(string method, JsonObject parameters)
        {
            Send(method, parameters, ++id);
            while (client.Read() is { } message)
                if (message["method"] is null && (int?)message["id"] == id)
                    return message;
            throw new InvalidOperationException("The server stopped");
        }

        Ask("initialize", new JsonObject());
        Send("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "lispish", ["version"] = 1, ["text"] = source }
        });
        JsonNode Published()
        {
            while (client.Read() is { } message)
                if ((string?)message["method"] == "textDocument/publishDiagnostics")
                    return message;
            throw new InvalidOperationException("The server stopped");
        }

        Published();
        var version = 1;
        var line = source.Count(c => c == '\n');

        // Each is timed from an edit of a server that has nothing left to do.
        void AfterEdit(string name, Func<int, (string Typed, string Closing)> edit)
        {
            var answered = new List<double>();
            var checkedAt = new List<double>();
            var warm = Stopwatch.StartNew();
            while (warm.Elapsed.TotalSeconds < 1) Once();
            answered.Clear();
            checkedAt.Clear();
            var bytes = GC.GetTotalAllocatedBytes(precise: true);
            for (var i = 0; i < Runs; i++) Once();
            var allocated = (GC.GetTotalAllocatedBytes(precise: true) - bytes) / (double)Runs;
            Row($"{name} completion, {functions} functions", answered, allocated);
            Row($"{name} diagnostics, {functions} functions", checkedAt, null);

            void Once()
            {
                var (typed, closing) = edit(++version);
                var watch = Stopwatch.StartNew();
                Send("textDocument/didChange", new JsonObject
                {
                    ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = version },
                    ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = source + typed + closing })
                });
                Send("textDocument/completion", new JsonObject
                {
                    ["textDocument"] = new JsonObject { ["uri"] = uri },
                    ["position"] = new JsonObject { ["line"] = line, ["character"] = typed.Length }
                }, ++id);
                var pending = 2;
                while (pending > 0 && client.Read() is { } message)
                {
                    if (message["method"] is null && (int?)message["id"] == id)
                    {
                        answered.Add(watch.Elapsed.TotalMilliseconds);
                        if (message["result"]?["items"] is not JsonArray { Count: > 0 })
                            throw new InvalidOperationException("Nothing was completed: " + message.ToJsonString());
                        pending--;
                    }
                    else if ((string?)message["method"] == "textDocument/publishDiagnostics")
                    {
                        checkedAt.Add(watch.Elapsed.TotalMilliseconds);
                        pending--;
                    }
                }
            }
        }

        AfterEdit("name", v => ($"(defn last{v} [(p :type point)] (:x p) (f", "))"));
        // The keys are those of the record that the type of q says it is.
        AfterEdit("key", v => ($"(defn last{v} [(p :type point)] (let [q p] (:", " q)))"));
        toServer.Complete();
        server.Join();
    }

    private static void Row(string name, List<double> times, double? allocated)
    {
        times.Sort();
        Console.WriteLine($"{name,-44} min {times[0],9:F1}  median {times[times.Count / 2],9:F1} ms       " +
                          (allocated is { } bytes ? $"{bytes / 1024 / 1024,8:F1} MB" : ""));
    }

    private static void Report(string name, Action action, int per = 1, string unit = "ms", double scale = 1)
    {
        var warm = Stopwatch.StartNew();
        do action();
        while (warm.Elapsed.TotalSeconds < 1);

        var times = new double[Runs];
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        for (var i = 0; i < Runs; i++)
        {
            var one = Stopwatch.StartNew();
            action();
            times[i] = one.Elapsed.TotalMilliseconds * scale / per;
        }

        var allocated = (GC.GetTotalAllocatedBytes(precise: true) - bytes) / (double)Runs / per;
        Array.Sort(times);
        Console.WriteLine($"{name,-44} min {times[0],9:F1}  median {times[Runs / 2],9:F1} {unit,-8} " +
                          (per > 1 ? $"{allocated,8:F0} B/call" : $"{allocated / 1024 / 1024,8:F1} MB"));
    }
}
