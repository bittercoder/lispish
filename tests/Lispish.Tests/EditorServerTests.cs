using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>
/// lispish lsp and lispish dap run as an editor runs them, to see that standard output carries only the protocol.
/// </summary>
public sealed class EditorServerTests : IDisposable
{
    private readonly ScriptFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_language_server_reports_diagnostics_and_writes_only_messages()
    {
        var uri = new Uri(Path.Combine(_folder.Path, "a.lsp")).AbsoluteUri;
        using var server = new ServerProcess("lsp");

        server.Send("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        Assert.Equal("lispish", (string?)server.Until(m => (int?)m["id"] == 1)["result"]!["serverInfo"]!["name"]);
        server.Send("""{"jsonrpc":"2.0","method":"initialized","params":{}}""");
        server.Send($$$"""
            {"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":
            {"uri":"{{{uri}}}","languageId":"lispish","version":1,"text":"(println (nothing-of-this-name))"} } }
            """);
        var published = server.Until(m => (string?)m["method"] == "textDocument/publishDiagnostics");
        Assert.NotEmpty(published["params"]!["diagnostics"]!.AsArray());
        server.Send("""{"jsonrpc":"2.0","id":2,"method":"shutdown"}""");
        server.Until(m => (int?)m["id"] == 2);
        server.Send("""{"jsonrpc":"2.0","method":"exit"}""");

        Assert.Equal(0, server.ExitCode());
    }

    [Fact]
    public void A_loaded_file_is_looked_at_again_when_its_loader_changes()
    {
        const string main = "(load \"other.lsp\")", other = "(println limit)";
        var loader = new Uri(_folder.Write("main.lsp", main)).AbsoluteUri;
        var loaded = new Uri(_folder.Write("other.lsp", other)).AbsoluteUri;
        using var server = new ServerProcess("lsp");

        int Said() => server.Until(m => (string?)m["method"] == "textDocument/publishDiagnostics"
            && (string?)m["params"]!["uri"] == loaded)["params"]!["diagnostics"]!.AsArray().Count;
        void Notify(string method, object parameters) =>
            server.Send(JsonSerializer.Serialize(new { jsonrpc = "2.0", method, @params = parameters }));
        void Open(string uri, string text) =>
            Notify("textDocument/didOpen", new { textDocument = new { uri, languageId = "lispish", version = 1, text } });

        server.Send("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        server.Until(m => (int?)m["id"] == 1);
        Open(loader, main);
        Open(loaded, other);
        Assert.Equal(1, Said());
        Notify("textDocument/didChange", new
        {
            textDocument = new { uri = loader, version = 2 },
            contentChanges = new[] { new { text = "(def limit 3)\n" + main } }
        });
        Assert.Equal(0, Said());
    }

    [Fact]
    public void A_debugged_program_has_an_empty_input_and_its_output_is_shown()
    {
        var (said, _) = Debug("""
            (println "from println")
            (System.Console:WriteLine "from .NET")
            (System.Console:Error.WriteLine "to standard error")
            (println (nil? (System.Console:ReadLine)))
            (System.Console:Write "with no line end")
            """);

        Assert.Equal("from println\nfrom .NET\nto standard error\ntrue\nwith no line end", said);
    }

    [Fact]
    public void A_debugged_program_cannot_reach_the_protocol_through_the_process()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs that are started are Unix's");

        var (said, errors) = Debug("""
            (defn run [name argument]
              (def process (System.Diagnostics.Process:Start name argument))
              (.WaitForExit process))
            (run "cat" "-")
            (run "echo" "from a child")
            (System.Diagnostics.Process:Start "sleep" "30")
            (def input (System.Console:OpenStandardInput))
            (println (.ReadByte input))
            (def output (System.Console:OpenStandardOutput))
            (def bytes (.GetBytes System.Text.Encoding:UTF8 "from the stream\n"))
            (.Write output bytes 0 (.Length bytes))
            (.Flush output)
            """, "from a child", "from the stream");

        Assert.Equal("-1\n", said);
        Assert.Contains("from a child", errors);
        Assert.Contains("from the stream", errors);
    }

    [Fact]
    public void A_program_that_replaces_the_console_writers_keeps_what_it_wrote_before()
    {
        var (said, _) = Debug("""
            (def closed (new System.IO.StreamWriter (new System.IO.MemoryStream)))
            (.Dispose closed)
            (System.Console:Write "before")
            (System.Console:SetOut closed)
            (System.Console:SetError closed)
            """);

        Assert.Equal("before", said);
    }

    [Fact]
    public void What_a_program_printed_comes_before_the_error_that_ends_it()
    {
        var (said, _) = Debug("""
            (System.Console:Write "Loading... ")
            (raise-error "the file is missing")
            """);

        Assert.StartsWith("Loading... error", said);
        Assert.Contains("the file is missing", said);
    }

    [Fact]
    public void A_server_whose_client_stops_reading_still_exits()
    {
        using var server = new ServerProcess("lsp");

        server.Send("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        server.Until(m => (int?)m["id"] == 1);
        server.StopReading();
        server.Send("""{"jsonrpc":"2.0","id":2,"method":"shutdown"}""");
        server.Send("""{"jsonrpc":"2.0","method":"exit"}""");

        Assert.Equal(0, server.WaitForExit());
    }

    /// <summary>
    /// Runs a program under lispish dap to its end. Gives what was sent as output, and what reached standard error.
    /// Waits until standard error contains each of <paramref name="awaitedErrors"/>.
    /// </summary>
    private (string Said, string Errors) Debug(string source, params string[] awaitedErrors)
    {
        var program = _folder.Write("main.lsp", source);
        using var adapter = new ServerProcess("dap");

        adapter.Send("""{"seq":1,"type":"request","command":"initialize","arguments":{}}""");
        adapter.Until(m => (string?)m["event"] == "initialized");
        adapter.Send($$$"""
            {"seq":2,"type":"request","command":"launch","arguments":{"program":{{{JsonValue.Create(program).ToJsonString()}}} } }
            """);
        adapter.Send("""{"seq":3,"type":"request","command":"configurationDone"}""");
        var said = new StringBuilder();
        adapter.Until(m =>
        {
            if ((string?)m["event"] == "output") said.Append((string?)m["body"]!["output"]);
            return (string?)m["event"] == "terminated";
        });
        adapter.Send("""{"seq":4,"type":"request","command":"disconnect"}""");
        adapter.Until(m => (int?)m["request_seq"] == 4);

        Assert.Equal(0, adapter.ExitCode());
        return (said.ToString().ReplaceLineEndings("\n"), adapter.Errors(awaitedErrors));
    }

    private sealed class ServerProcess : IDisposable
    {
        private readonly Process _process;
        private readonly JsonRpc _rpc;
        private readonly ConcurrentQueue<string> _errors = new();

        // Standard error is read on another thread, which can lag behind the server's exit. Waiting for the end of the
        // stream would not work, because a process that the server started may still hold it.
        public string Errors(params string[] awaited)
        {
            var errors = "";
            SpinWait.SpinUntil(() =>
            {
                errors = string.Join('\n', _errors);
                return awaited.All(errors.Contains);
            }, TimeSpan.FromSeconds(30));
            return errors;
        }

        /// <summary>Stops reading what the server writes, as a client that has gone does.</summary>
        public void StopReading() => _process.StandardOutput.Close();

        public int WaitForExit()
        {
            Assert.True(_process.WaitForExit(TimeSpan.FromSeconds(30)), "The server did not exit");
            return _process.ExitCode;
        }

        public ServerProcess(string command)
        {
            var start = BuiltLispish.StartInfo(command);
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            _process = Process.Start(start)!;
            _process.ErrorDataReceived += (_, line) =>
            {
                if (line.Data is not null) _errors.Enqueue(line.Data);
            };
            _process.BeginErrorReadLine();
            _rpc = new JsonRpc(_process.StandardOutput.BaseStream, _process.StandardInput.BaseStream);
        }

        public void Send(string message) => _rpc.Write(JsonNode.Parse(message)!);

        public JsonNode Until(Predicate<JsonNode> wanted)
        {
            while (true)
            {
                var read = Task.Run(Next);
                Assert.True(read.Wait(TimeSpan.FromSeconds(30)), "The server said nothing for 30 seconds");
                if (wanted(read.Result)) return read.Result;
            }
        }

        // Reads one message, and fails on any byte of standard output that is not part of one.
        private JsonNode Next()
        {
            var output = _process.StandardOutput.BaseStream;
            var header = new StringBuilder();
            while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                var read = output.ReadByte();
                Assert.True(read >= 0, $"Standard output ended after '{header}'");
                header.Append((char)read);
            }

            var match = System.Text.RegularExpressions.Regex.Match(header.ToString(), @"\AContent-Length: (\d+)\r\n\r\n\z");
            Assert.True(match.Success, $"Standard output holds what is not a message: {header}");
            var body = new byte[int.Parse(match.Groups[1].Value)];
            output.ReadExactly(body);
            return JsonNode.Parse(body)!;
        }

        public int ExitCode()
        {
            var code = WaitForExit();
            // The output does not end while a process that the program started still holds it.
            var after = Task.Run(_process.StandardOutput.BaseStream.ReadByte);
            Assert.True(after.Wait(TimeSpan.FromSeconds(10)), "Standard output was left open");
            Assert.Equal(-1, after.Result);
            return code;
        }

        public void Dispose()
        {
            if (!_process.HasExited) _process.Kill(true);
            _process.Dispose();
        }
    }
}
