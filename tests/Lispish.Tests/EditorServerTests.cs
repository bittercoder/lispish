using System.Diagnostics;
using System.Text;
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
    public void A_debugged_program_cannot_read_or_write_the_protocol()
    {
        var program = _folder.Write("main.lsp", """
            (println "from println")
            (System.Console:WriteLine "from .NET")
            (System.Console:Error.WriteLine "to standard error")
            (println (nil? (System.Console:ReadLine)))
            (System.Console:Write "with no line end")
            """);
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

        Assert.Equal("from println\nfrom .NET\nto standard error\ntrue\nwith no line end", said.ToString().ReplaceLineEndings("\n"));
        Assert.Equal(0, adapter.ExitCode());
    }

    /// <summary>A server started from the build of lispish beside these tests.</summary>
    private sealed class ServerProcess : IDisposable
    {
        private readonly Process _process;
        private readonly JsonRpc _rpc;

        public ServerProcess(string command)
        {
            var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path
                ? path
                : "dotnet";
            _process = Process.Start(new ProcessStartInfo(host,
                [Path.Combine(AppContext.BaseDirectory, "Lispish.dll"), command])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true
            })!;
            _rpc = new JsonRpc(_process.StandardOutput.BaseStream, _process.StandardInput.BaseStream);
        }

        public void Send(string message) => _rpc.Write(JsonNode.Parse(message)!);

        // JsonRpc skips what is not a header, so what else was written is looked for by the test of each header.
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
            Assert.True(_process.WaitForExit(TimeSpan.FromSeconds(30)), "The server did not exit");
            Assert.Equal(-1, _process.StandardOutput.BaseStream.ReadByte());
            return _process.ExitCode;
        }

        public void Dispose()
        {
            if (!_process.HasExited) _process.Kill(true);
            _process.Dispose();
        }
    }
}
