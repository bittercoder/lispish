using System.IO.Pipelines;
using System.Text.Json.Nodes;
using Lispish.DebugAdapter;
using Lispish.LanguageServer;

namespace Lispish.DebugAdapter.Tests;

/// <summary>A client of the adapter: sends requests, and keeps the events that arrive while it waits for an answer.</summary>
internal sealed class Client : IDisposable
{
    private readonly JsonRpc _toAdapter, _fromAdapter;
    private readonly List<JsonNode> _events = [];
    private readonly Task<int> _running;
    private int _seq;

    public Client()
    {
        Pipe requests = new(), replies = new();
        _toAdapter = new JsonRpc(Stream.Null, requests.Writer.AsStream());
        _fromAdapter = new JsonRpc(replies.Reader.AsStream(), Stream.Null);
        var adapter = new Adapter(new JsonRpc(requests.Reader.AsStream(), replies.Writer.AsStream()));
        _running = Task.Run(adapter.Run);
    }

    public JsonNode Request(string command, JsonObject? arguments = null)
    {
        var seq = ++_seq;
        _toAdapter.Write(new JsonObject
        {
            ["seq"] = seq, ["type"] = "request", ["command"] = command, ["arguments"] = arguments ?? [],
        });
        while (true)
        {
            var message = Next();
            if (message["type"]!.GetValue<string>() == "response" && message["request_seq"]!.GetValue<int>() == seq)
                return message;
            _events.Add(message);
        }
    }

    /// <summary>The next event of this name. The stops that only say what a stop holds are left to <see cref="Held"/>.</summary>
    public JsonNode Event(string name) => First(e => e["event"]?.GetValue<string>() == name && !IsHeld(e));

    /// <summary>The next stopped event for a process that is held by a stop in another.</summary>
    public JsonNode Held() => First(IsHeld);

    private static bool IsHeld(JsonNode e) =>
        e["event"]?.GetValue<string>() == "stopped" && e["body"]!["preserveFocusHint"]?.GetValue<bool>() == true;

    private JsonNode First(Predicate<JsonNode> wanted)
    {
        while (true)
        {
            if (_events.FindIndex(wanted) is >= 0 and var found)
            {
                var result = _events[found];
                _events.RemoveAt(found);
                return result;
            }
            _events.Add(Next());
        }
    }

    /// <summary>The events of this name that have arrived, in order, and are kept.</summary>
    public List<JsonNode> Events(string name) => [.. _events.Where(e => e["event"]?.GetValue<string>() == name)];

    public IEnumerable<string> Output() =>
        _events.Where(e => e["event"]?.GetValue<string>() == "output").Select(e => e["body"]!["output"]!.GetValue<string>());

    private JsonNode Next()
    {
        var read = Task.Run(_fromAdapter.Read);
        if (!read.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("The adapter said nothing for 20 seconds");
        return read.Result ?? throw new EndOfStreamException();
    }

    public void Dispose()
    {
        try { Request("disconnect"); } catch (Exception) { /* it has gone */ }
    }
}

public sealed partial class AdapterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-dap").FullName;
    private readonly Client _client;

    public AdapterTests()
    {
        // Where the adapter writes a package's files, which is not to be the user's cache. Its thread inherits this.
        Packages.TestCache.Value = Path.Combine(_folder, ".cache");
        _client = new Client();
    }

    public void Dispose()
    {
        _client.Dispose();
        Directory.Delete(_folder, true);
    }

    internal string Program(string text)
    {
        var path = Path.Combine(_folder, "program.lsp");
        File.WriteAllText(path, text);
        return path;
    }

    private static string Repository()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Lispish.slnx"))) return d.FullName;
        throw new InvalidOperationException("The repository was not found");
    }

    internal void Start(string program, JsonObject? launch = null, params (string Source, int[] Lines)[] breakpoints)
    {
        _client.Request("initialize", new JsonObject { ["adapterID"] = "lispish" });
        _client.Event("initialized");
        launch ??= [];
        launch["program"] = program;
        Assert.True(_client.Request("launch", launch)["success"]!.GetValue<bool>());
        foreach (var (source, lines) in breakpoints)
            _client.Request("setBreakpoints", new JsonObject
            {
                ["source"] = new JsonObject { ["path"] = source },
                ["breakpoints"] = new JsonArray([..lines.Select(l => (JsonNode)new JsonObject { ["line"] = l })]),
            });
        _client.Request("configurationDone");
    }

    private JsonNode Top()
    {
        var frames = _client.Request("stackTrace")["body"]!["stackFrames"]!.AsArray();
        return frames[0]!;
    }

    private const string Add = "(defn add [a b]\n  (+ a b))\n(def x (add 1 2))\n(println x)\n";

    [Fact]
    public void AttachingIsRefused()
    {
        var response = _client.Request("attach");

        Assert.False(response["success"]!.GetValue<bool>());
        Assert.Equal("lispish dap launches the program itself, so it cannot attach to one",
            response["message"]!.GetValue<string>());
    }

    [Fact]
    public void AStoppedProgramShowsItsFramesAndLocals()
    {
        var path = Program(Add);
        Start(path, null, (path, [2]));

        var stopped = _client.Event("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());
        var frames = _client.Request("stackTrace")["body"]!["stackFrames"]!.AsArray();
        Assert.Equal(["add", "<top-level>"], frames.Select(f => f!["name"]!.GetValue<string>()));
        Assert.Equal(2, frames[0]!["line"]!.GetValue<int>());

        var frame = frames[0]!["id"]!.GetValue<int>();
        var scope = _client.Request("scopes", new JsonObject { ["frameId"] = frame })["body"]!["scopes"]![0]!;
        var variables = _client.Request("variables", new JsonObject { ["variablesReference"] = scope["variablesReference"]!.GetValue<int>() })
            ["body"]!["variables"]!.AsArray();
        Assert.Equal(["a=1", "b=2"], variables.Select(v => $"{v!["name"]}={v["value"]}"));

        var evaluated = _client.Request("evaluate", new JsonObject { ["expression"] = "(* a 10)", ["frameId"] = frame });
        Assert.Equal("10", evaluated["body"]!["result"]!.GetValue<string>());

        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void WhatIsEvaluatedIsReadByThePausedFilesReader()
    {
        var path = Program("(require lispish.common-lisp)\n(def ~x 5)\n(println ~x)\n");
        Start(path, null, (path, [3]));
        _client.Event("stopped");

        var frame = Top()["id"]!.GetValue<int>();
        var evaluated = _client.Request("evaluate", new JsonObject { ["expression"] = "(+ ~x 1)", ["frameId"] = frame });
        Assert.Equal("6", evaluated["body"]?["result"]?.GetValue<string>());

        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void SteppingMovesTheStop()
    {
        var path = Program(Add);
        Start(path, null, (path, [3]));
        _client.Event("stopped");
        _client.Request("stepIn");
        var stopped = _client.Event("stopped");
        Assert.Equal("step", stopped["body"]!["reason"]!.GetValue<string>());
        Assert.Equal("add", Top()["name"]!.GetValue<string>());
        _client.Request("stepOut");
        _client.Event("stopped");
        Assert.Equal(4, Top()["line"]!.GetValue<int>());
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void StoppingOnEntryStopsAtTheFirstLine()
    {
        var path = Program(Add);
        Start(path, new JsonObject { ["stopOnEntry"] = true });
        Assert.Equal("entry", _client.Event("stopped")["body"]!["reason"]!.GetValue<string>());
        Assert.Equal(1, Top()["line"]!.GetValue<int>());
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void AnErrorIsShownAndEndsTheProgram()
    {
        var path = Program("(def a 1)\n(nope)\n");
        Start(path);
        _client.Event("terminated");
        Assert.Contains(_client.Output(), line => line.Contains("nope"));
    }

    [Fact]
    public void AGoBlockThatFailedUnseenIsToldOfBeforeTheProgramEnds()
    {
        var path = Program("(go (first 5))\n");
        Start(path);
        _client.Event("terminated");
        Assert.Contains(_client.Output(), line => line.StartsWith("A go block failed and nothing was waiting for it:"));
    }

    [Fact]
    public void AListIsOpenedIntoItsItems()
    {
        var path = Program("(defn f [xs]\n  (first xs))\n(f '(7 8))\n");
        Start(path, null, (path, [2]));
        _client.Event("stopped");
        var frame = Top()["id"]!.GetValue<int>();
        var scope = _client.Request("scopes", new JsonObject { ["frameId"] = frame })["body"]!["scopes"]![0]!;
        var xs = _client.Request("variables", new JsonObject { ["variablesReference"] = scope["variablesReference"]!.GetValue<int>() })
            ["body"]!["variables"]![0]!;
        var items = _client.Request("variables", new JsonObject { ["variablesReference"] = xs["variablesReference"]!.GetValue<int>() })
            ["body"]!["variables"]!.AsArray();
        Assert.Equal(["[0]=7", "[1]=8"], items.Select(v => $"{v!["name"]}={v["value"]}"));
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void ABreakpointInTheCoreLibraryShowsItsEmbeddedSource()
    {
        var path = Program("(second '(1 2 3))\n");
        const string core = "lispish-embedded:/core/lists.lsp";
        Start(path, null, (core, [4]));

        _client.Event("stopped");
        var top = Top();
        Assert.Equal("second", top["name"]!.GetValue<string>());
        var source = top["source"]!;
        Assert.Equal(core, source["path"]!.GetValue<string>());
        var content = _client.Request("source", new JsonObject { ["sourceReference"] = source["sourceReference"]!.GetValue<int>() })
            ["body"]!["content"]!.GetValue<string>();
        Assert.Contains("(defn second", content);
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void ASourceRootThatHasTheSameTextStandsForTheEmbeddedFile()
    {
        var path = Program("(second '(1 2 3))\n");
        var root = Path.Combine(Repository(), "src", "Lispish");
        var real = Path.Combine(root, "lib", "core", "lists.lsp");
        // A breakpoint set in the real file stops in the embedded code.
        Start(path, new JsonObject { ["lispishSourceRoot"] = root }, (real, [4]));

        _client.Event("stopped");
        var top = Top();
        Assert.Equal("second", top["name"]!.GetValue<string>());
        Assert.Equal(real, top["source"]!["path"]!.GetValue<string>());
        Assert.Null(top["source"]!["sourceReference"]);
        _client.Request("continue");
        _client.Event("terminated");
    }

    private const string Workers = """
        (defn-async handle [name]
          (receive :go (println "got" name))
          (println name))
        (def a (spawn (fn-async [] (await (handle "a")))))
        (def b (spawn (fn-async [] (await (handle "b")))))
        (send b :go)
        (await (wait-exit b))
        (send a :go)
        (await (wait-exit a))
        """;

    [Fact]
    public void EachProcessIsAThreadWithTheCallsItIsWaitingIn()
    {
        var path = Program(Workers);
        Start(path, null, (path, [3]));
        var stopped = _client.Event("stopped");
        var thread = stopped["body"]!["threadId"]!.GetValue<int>();
        Assert.StartsWith("Stopped in process", stopped["body"]!["text"]!.GetValue<string>());

        var threads = _client.Request("threads")["body"]!["threads"]!.AsArray();
        var names = threads.Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("main", names);
        Assert.Equal(2, names.Count(n => n.StartsWith("process ")));

        // The other process has not had its message, so it waits in receive, on line 2.
        var waiting = threads.Single(t => t!["id"]!.GetValue<int>() != thread && t["name"]!.GetValue<string>().StartsWith("process "))!;
        var frames = _client.Request("stackTrace", new JsonObject { ["threadId"] = waiting["id"]!.GetValue<int>() })
            ["body"]!["stackFrames"]!.AsArray();
        Assert.Equal("handle", frames[0]!["name"]!.GetValue<string>());
        Assert.Equal(2, frames[0]!["line"]!.GetValue<int>());

        _client.Request("continue");
        _client.Event("stopped"); // the other process, which then has its message
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void AStoppedProcessShowsWhatItIs()
    {
        var path = Program(Workers);
        Start(path, null, (path, [3]));
        _client.Event("stopped");
        var top = Top();
        var scopes = _client.Request("scopes", new JsonObject { ["frameId"] = top["id"]!.GetValue<int>() })["body"]!["scopes"]!.AsArray();
        Assert.Equal(["Locals"], scopes.Take(1).Select(s => s!["name"]!.GetValue<string>()));
        var process = scopes.Single(s => s!["name"]!.GetValue<string>().StartsWith("Process "))!;
        var variables = _client.Request("variables", new JsonObject { ["variablesReference"] = process["variablesReference"]!.GetValue<int>() })
            ["body"]!["variables"]!.AsArray().ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());
        Assert.Equal(":running", variables["status"]);
        Assert.Equal("0", variables["mailbox-length"]);
        Assert.Contains("parent", variables.Keys);
        Assert.Contains("mailbox", variables.Keys);
        _client.Request("continue");
        _client.Event("stopped"); // the other process, which then has its message
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void AStopInAProcessPausesTheOtherProcesses()
    {
        var path = Program("""
            (def ticks (atom 0))
            (defn-async ticker []
              (receive (after 1 (swap! ticks inc)))
              (await (ticker)))
            (defn-async stopper []
              (receive (after 50 nil))
              (println "stop here"))
            (spawn (fn-async [] (await (ticker))))
            (def s (spawn (fn-async [] (await (stopper)))))
            (await (wait-exit s))
            """);
        Start(path, null, (path, [7]));
        _client.Event("stopped");

        var before = Ticks();
        Thread.Sleep(300);
        Assert.Equal(before, Ticks());
        _client.Request("continue");
        _client.Event("terminated");

        string Ticks()
        {
            var reply = _client.Request("evaluate", new JsonObject { ["expression"] = "(deref ticks)" });
            Assert.True(reply["success"]!.GetValue<bool>(), reply.ToJsonString());
            return reply["body"]!["result"]!.GetValue<string>();
        }
    }

    [Fact]
    public void AStopInAProcessMarksTheProcessesItHoldsAsStopped()
    {
        var path = Program(Workers);
        Start(path, null, (path, [3]));
        var stopped = _client.Event("stopped")["body"]!;
        Assert.False(stopped["allThreadsStopped"]!.GetValue<bool>()); // the main code goes on

        var held = _client.Held()["body"]!;
        Assert.False(held["allThreadsStopped"]!.GetValue<bool>());
        Assert.NotEqual(stopped["threadId"]!.GetValue<int>(), held["threadId"]!.GetValue<int>());
        Assert.NotEqual(1, held["threadId"]!.GetValue<int>());
        Assert.Equal($"Held by a stop in process {stopped["threadId"]!.GetValue<int>() - 1}", held["description"]!.GetValue<string>());

        // Stepping lets it go again, which the editor has to be told: it takes it that only one thread went on.
        _client.Request("next", new JsonObject { ["threadId"] = stopped["threadId"]!.GetValue<int>() });
        var continued = _client.Event("continued")["body"]!;
        Assert.Equal(held["threadId"]!.GetValue<int>(), continued["threadId"]!.GetValue<int>());
        Assert.False(continued["allThreadsContinued"]!.GetValue<bool>());

        _client.Event("stopped"); // the other process, which then has its message
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void AStopInTheMainCodeMarksNoOtherThreadAsStopped()
    {
        var path = Program("""
            (defn-async waiter [] (receive :go nil))
            (def w (spawn (fn-async [] (await (waiter)))))
            (println "stop here")
            (send w :go)
            (await (wait-exit w))
            """);
        Start(path, null, (path, [3]));
        var stopped = _client.Event("stopped")["body"]!;
        Assert.Equal(1, stopped["threadId"]!.GetValue<int>());
        Assert.False(stopped["allThreadsStopped"]!.GetValue<bool>());
        _client.Request("continue");
        _client.Event("terminated");
        Assert.DoesNotContain(_client.Events("stopped"), e => e["body"]!["preserveFocusHint"] is not null);
    }

    [Fact]
    public void SteppingDoesNotGoIntoTheCoreLibraryUnlessAsked()
    {
        var path = Program("(def a 1)\n(second '(1 2 3))\n(def b 2)\n");
        Start(path, null, (path, [2]));
        _client.Event("stopped");
        _client.Request("stepIn");
        _client.Event("stopped");
        Assert.Equal(3, Top()["line"]!.GetValue<int>());
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void SteppingCanGoIntoTheCoreLibrary()
    {
        var path = Program("(def a 1)\n(second '(1 2 3))\n(def b 2)\n");
        Start(path, new JsonObject { ["stepIntoCore"] = true }, (path, [2]));
        _client.Event("stopped");
        _client.Request("stepIn");
        _client.Event("stopped");
        Assert.Equal("second", Top()["name"]!.GetValue<string>());
        _client.Request("continue");
        _client.Event("terminated");
    }
}
