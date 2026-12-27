using System.Text;
using System.Text.Json.Nodes;
using Lispish.LanguageServer;

namespace Lispish.DebugAdapter;

/// <summary>
/// A Debug Adapter Protocol server for a Lispish program: it runs the program, and stops it at the breakpoints it is
/// given and as it is stepped. The program is one thread that waits, while stopped, for a request to go on.
/// </summary>
internal sealed partial class Adapter(JsonRpc rpc)
{
    private readonly object _writing = new();
    private int _seq;

    private Evaluator? _evaluator;
    private Debugger? _debugger;
    private string _program = "";
    // The project.lsp to run, where what was launched is a project or its main file.
    private string? _project;
    private bool _launchedMain;
    private string[] _arguments = [];
    private bool _stopOnEntry, _entered;
    private Thread? _thread;
    private bool _running;

    private Stop? _stop;
    private readonly SemaphoreSlim _resume = new(0);
    private Resume _next;
    private readonly object _stopping = new(); // only one thread is stopped at a time
    private readonly List<int> _held = []; // the threads of the processes that the stop holds
    private readonly object _telling = new(); // so that a request to go on waits until the whole stop has been told of

    // What a stop shows, which is dropped as soon as the program goes on.
    private readonly List<Func<JsonArray>> _references = [];
    private readonly List<(DebugFrame Frame, long? Pid)> _frames = [];

    // Embedded files, and where a checkout has the same text: by id, and by that path.
    private readonly Dictionary<string, string> _pathOf = [];
    private readonly Dictionary<string, string> _idOf = [];
    private readonly Dictionary<string, int> _referenceOf = [];
    private readonly List<string> _referenced = [];

    /// <summary>Serves a debugger on standard input and output, and ends the process when it disconnects.</summary>
    public static void RunOnStandardStreams()
    {
        var adapter = new Adapter(JsonRpc.OnStandardStreams());
        Console.SetOut(adapter.ProgramOut);
        Console.SetError(adapter.ProgramError);
        // Exiting the process stops a program that is still running from keeping the adapter alive.
        System.Environment.Exit(adapter.Run());
    }

    /// <summary>Handles requests until the client disconnects. Returns the exit code.</summary>
    public int Run()
    {
        // A stopped program goes on only when a request says so, so no request may wait for it.
        var outer = Debugger.MustNotWait;
        Debugger.MustNotWait = true;
        try
        {
            return Serve();
        }
        finally
        {
            Debugger.MustNotWait = outer;
        }
    }

    private int Serve()
    {
        while (rpc.Read() is { } message)
        {
            if (message["type"]?.GetValue<string>() != "request") continue;
            var command = message["command"]!.GetValue<string>();
            var arguments = message["arguments"] as JsonObject ?? [];
            try
            {
                var body = Handle(command, arguments, out var done);
                Respond(message, true, body);
                AfterResponse(command);
                if (done) return 0;
            }
            // Whatever it is, one request fails and the session goes on.
            catch (Exception e)
            {
                Respond(message, false, new JsonObject { ["error"] = new JsonObject { ["id"] = 1, ["format"] = e.Message } },
                    e.Message);
            }
        }
        return 0;
    }

    // Writers for what the program prints, which is sent as output events. They are kept here because the program can
    // replace the console's writers, and a last line with no line end is still in these.
    private TextWriter ProgramOut => field ??= TextWriter.Synchronized(new EventWriter(this, "stdout"));
    private TextWriter ProgramError => field ??= TextWriter.Synchronized(new EventWriter(this, "stderr"));

    private void FlushProgramOutput()
    {
        ProgramOut.Flush();
        ProgramError.Flush();
    }

    private JsonObject? Handle(string command, JsonObject a, out bool done)
    {
        done = false;
        switch (command)
        {
            case "initialize":
                return new JsonObject
                {
                    ["supportsConfigurationDoneRequest"] = true,
                    ["supportsEvaluateForHovers"] = true,
                    ["supportsTerminateRequest"] = true,
                    ["supportsFunctionBreakpoints"] = true,
                    ["supportsConditionalBreakpoints"] = true,
                    ["supportsHitConditionalBreakpoints"] = true,
                };
            case "launch": Launch(a); return null;
            case "attach": throw new InvalidOperationException("lispish dap launches the program itself, so it cannot attach to one");
            case "setBreakpoints": return SetBreakpoints(a);
            case "setFunctionBreakpoints": return SetFunctionBreakpoints(a);
            case "setExceptionBreakpoints": return new JsonObject();
            case "configurationDone": return null; // the program starts once this has been answered (AfterResponse)
            case "threads": return Threads();
            case "stackTrace": return StackTrace(a);
            case "scopes": return Scopes(a);
            // A value's printer is Lispish code, which must not stop while the adapter is waiting for it.
            case "variables": return Debugger.Quietly(() => Variables(a));
            case "evaluate": return Debugger.Quietly(() => Evaluate(a));
            case "lispish/flows": return Flows();
            case "lispish/flowGraph": return FlowGraph(a);
            case "lispish/flowControl": return FlowControl(a);
            case "lispish/flowStep": return FlowStep(a);
            case "source": return Source(a);
            case "continue": Go(Resume.Continue); return new JsonObject { ["allThreadsContinued"] = true };
            case "next": Go(Resume.StepOver); return null;
            case "stepIn": Go(Resume.StepIn); return null;
            case "stepOut": Go(Resume.StepOut); return null;
            case "pause": _debugger?.Pause(); return null;
            case "terminate":
            case "disconnect":
                done = true;
                _watcher?.Dispose();
                if (_stop is not null) Go(Resume.Continue);
                return null;
            default: throw new InvalidOperationException($"{command} is not supported");
        }
    }

    private void AfterResponse(string command)
    {
        switch (command)
        {
            case "initialize": Send("initialized"); break;
            case "configurationDone": StartProgram(); break;
        }
    }

    // --- launching ---

    private void Launch(JsonObject a)
    {
        _program = Path.GetFullPath(a["program"]?.GetValue<string>()
            ?? throw new ArgumentException(
                $"launch needs a program: the file to run, or a project's folder or {Project.FileName}"));
        const string what = "Set program to a .lsp file";
        _launchedMain = false;
        _project = Project.Find(_program);
        if (_project is null)
        {
            if (Directory.Exists(_program))
                throw new IOException(
                    $"{_program} is a folder with no {Project.FileName}. {what}, or add a {Project.FileName} to the folder.");
            if (!File.Exists(_program))
                throw new IOException(
                    $"There is no file {_program}. {what}, or to a project's folder or {Project.FileName}.");
            _project = Project.RunBy(_program, out var unreadable);
            _launchedMain = _project is not null;
            if (unreadable is not null)
                Output("console",
                    $"A {Project.FileName} could not be read, so {Path.GetFileName(_program)} is run on its own: {unreadable.Message}\n");
        }
        _arguments = a["args"] is JsonArray args ? [..args.Select(x => x!.GetValue<string>())] : [];
        _stopOnEntry = a["stopOnEntry"]?.GetValue<bool>() ?? false;
        if (a["cwd"]?.GetValue<string>() is { } cwd) Directory.SetCurrentDirectory(cwd);

        // One thread for the processes, so that a stop in one of them holds the others too.
        _evaluator = new Evaluator
        {
            ProcessThreads = 1,
            UnhandledCallbackError = error => Console.Error.WriteLine(
                $"Unhandled error in a function that .NET called:\n{DiagnosticRenderer.Render(error)}"),
            UnseenFailed = said => Output("stderr", said + "\n")
        };
        _debugger = new Debugger(_evaluator) { StepIntoLibrary = a["stepIntoCore"]?.GetValue<bool>() ?? false };
        _debugger.Stopped += OnStopped;
        _debugger.FlowStepped += OnFlowStepped;
        _debugger.BreakOnFlowError = a["breakOnFlowError"]?.GetValue<bool>() ?? false;
        StartWatching(a["flowStateIntervalMs"]?.GetValue<int>() ?? DefaultFlowStateIntervalMs);
        if (a["lispishSourceRoot"]?.GetValue<string>() is { Length: > 0 } root) MapSourceRoot(root);
    }

    // A checkout's copy of an embedded file stands for it if its text is the same, so that what is set in the file is
    // what is stopped at. If it is not the same, the lines would not be those of the code that runs.
    private void MapSourceRoot(string root)
    {
        foreach (var id in EmbeddedSources.All())
        {
            var relative = id[EmbeddedSources.Scheme.Length..].TrimStart('/');
            var path = Path.GetFullPath(Path.Combine(root, "lib", relative.StartsWith("lib/", StringComparison.Ordinal) ? relative[4..] : relative));
            if (!File.Exists(path)) continue;
            var embedded = EmbeddedSources.Read(id);
            if (embedded?.ReplaceLineEndings("\n") == File.ReadAllText(path).ReplaceLineEndings("\n"))
            {
                _pathOf[id] = path;
                _idOf[path] = id;
            }
            else Output("console", $"{path} is not the file that is embedded as {id}, so that is shown instead.\n");
        }
    }

    private void StartProgram()
    {
        if (_evaluator is null || _running) return;
        _running = true;
        if (_stopOnEntry) _debugger!.Pause();
        _thread = new Thread(RunProgram, maxStackSize: 256 * 1024 * 1024) { IsBackground = true, Name = "lispish program" };
        _thread.Start();
    }

    private void RunProgram()
    {
        var code = 0;
        try
        {
            _evaluator!.DefineArguments(_arguments);
            // A project's version is checked and its packages loaded before any of the program is read.
            var main = _project is null ? null : Project.Open(_project, _evaluator).Main;
            // A main file that was launched by name is run by that name, which is what the editor's breakpoints have.
            _evaluator.EvalFile(main is null || _launchedMain ? _program : main);
            FlushProgramOutput();
            _evaluator.ReportUnseenFailures();
        }
        catch (Exception e) // or the adapter would end with the program, and the editor lose the session
        {
            FlushProgramOutput();
            Output("stderr", DiagnosticRenderer.Render(e, false) + "\n");
            code = 1;
        }
        FlushProgramOutput();
        _watcher?.Tick(); // a flow that ended with the program is told of before the program is
        Send("exited", new JsonObject { ["exitCode"] = code });
        Send("terminated");
    }

    // --- stopping ---

    // Runs on the thread of the program, which waits here for a request to go on.
    private Resume OnStopped(Stop stop)
    {
        lock (_stopping)
        {
            _references.Clear();
            _frames.Clear();
            _stop = stop;
            var reason = stop.Reason switch
            {
                StopReason.Breakpoint => "breakpoint",
                StopReason.FunctionBreakpoint => "function breakpoint",
                StopReason.FlowError => "exception",
                StopReason.Pause when !_entered => "entry",
                StopReason.Pause => "pause",
                _ => "step",
            };
            _entered = true;
            var stopped = new JsonObject { ["reason"] = reason, ["threadId"] = stop.ThreadId, ["allThreadsStopped"] = false };
            if (stop.Description is { } description)
            {
                stopped["text"] = description;
                stopped["description"] = description;
            }
            else if (stop.Process is { } process)
                stopped["text"] = $"Stopped in process {process.Pid}{(process.Name is { } name ? $" ({name})" : "")}";
            lock (_telling)
            {
                Send("stopped", stopped);
                if (stop.Process is { OnProcessThread: true } holder) TellHeld(holder.Pid);
            }
            _resume.Wait();
            _stop = null;
            return _next;
        }
    }

    // The processes share one thread, so a stop in one holds the rest, and they are shown as stopped, with their calls.
    // The main code and flows outside processes are not held, so the stop does not say that all threads are stopped.
    private void TellHeld(long holder)
    {
        foreach (var thread in _debugger!.Threads())
        {
            if (thread.Pid is not { } pid || pid == holder) continue;
            _held.Add(thread.Id);
            Send("stopped", new JsonObject
            {
                ["reason"] = "pause", ["description"] = $"Held by a stop in process {holder}",
                ["threadId"] = thread.Id, ["allThreadsStopped"] = false, ["preserveFocusHint"] = true,
            });
        }
    }

    private void Go(Resume how)
    {
        lock (_telling)
        {
            // A client takes it that a step lets only its own thread go on, so it is told that the held ones do too.
            // To "continue", the response says that all threads do.
            if (how != Resume.Continue)
                foreach (var id in _held)
                    Send("continued", new JsonObject { ["threadId"] = id, ["allThreadsContinued"] = false });
            _held.Clear();
        }
        if (_stop is null) throw new InvalidOperationException("The program is not stopped");
        _next = how;
        _references.Clear();
        _frames.Clear();
        _resume.Release();
    }

    // The program's own thread, and each process that is alive, so that where each is waiting can be seen.
    private JsonObject Threads()
    {
        var threads = new JsonArray();
        var listed = _debugger?.Threads() ?? [];
        foreach (var thread in listed)
            threads.Add(new JsonObject { ["id"] = thread.Id, ["name"] = thread.Name });
        if (listed.All(t => t.Id != 1)) threads.Insert(0, new JsonObject { ["id"] = 1, ["name"] = "main" });
        return new JsonObject { ["threads"] = threads };
    }

    private JsonObject StackTrace(JsonObject a)
    {
        var frames = new JsonArray();
        var id = a["threadId"]?.GetValue<int>() ?? _stop?.ThreadId ?? 1;
        IReadOnlyList<DebugFrame> shown = [];
        long? pid = null;
        if (_stop is { } stop && stop.ThreadId == id)
        {
            shown = stop.Frames;
            pid = stop.Process?.Pid;
        }
        else if (_debugger?.Threads().FirstOrDefault(t => t.Id == id) is { } thread)
        {
            shown = thread.Frames;
            pid = thread.Pid;
        }

        foreach (var f in shown)
        {
            _frames.Add((f, pid));
            var frame = new JsonObject
            {
                ["id"] = _frames.Count, ["name"] = f.Name, ["line"] = f.Line, ["column"] = Math.Max(f.Column, 1),
                ["presentationHint"] = f.IsLibrary ? "subtle" : "normal",
            };
            if (SourceOf(f.Source) is { } source)
            {
                frame["source"] = source;
                if (f.IsLibrary) source["presentationHint"] = "deemphasize";
            }
            frames.Add(frame);
        }
        return new JsonObject { ["stackFrames"] = frames, ["totalFrames"] = frames.Count };
    }

    private JsonObject? SourceOf(string? id)
    {
        if (id is null) return null;
        // A file in a package is written to disk, where the editor opens it and sets breakpoints in it.
        if (PackagePath.Is(id))
            return new JsonObject { ["name"] = Path.GetFileName(id), ["path"] = PackagePath.Materialize(id) };
        if (!EmbeddedSources.IsEmbedded(id))
            return new JsonObject { ["name"] = Path.GetFileName(id), ["path"] = id };
        var name = Path.GetFileName(id);
        if (_pathOf.TryGetValue(id, out var path)) return new JsonObject { ["name"] = name, ["path"] = path };
        if (!_referenceOf.TryGetValue(id, out var reference))
        {
            _referenced.Add(id);
            _referenceOf[id] = reference = _referenced.Count;
        }
        return new JsonObject { ["name"] = name, ["path"] = id, ["sourceReference"] = reference };
    }

    private JsonObject Source(JsonObject a)
    {
        var id = a["source"] is JsonObject s ? IdOf(s) : null;
        if (a["sourceReference"]?.GetValue<int>() is > 0 and var r && r <= _referenced.Count) id = _referenced[r - 1];
        var text = id is null ? null : EmbeddedSources.Read(id) ?? (File.Exists(id) ? File.ReadAllText(id) : null);
        return new JsonObject { ["content"] = text ?? throw new IOException("There is no such source"), ["mimeType"] = "text/x-lispish" };
    }

    // What a source from the client is called in the debugger: its path, or an embedded file's id.
    private string? IdOf(JsonObject source)
    {
        if (source["sourceReference"]?.GetValue<int>() is > 0 and var r && r <= _referenced.Count) return _referenced[r - 1];
        var path = source["path"]?.GetValue<string>();
        if (path is null || EmbeddedSources.IsEmbedded(path)) return path;
        var full = Path.GetFullPath(path);
        return _idOf.GetValueOrDefault(full) ?? PackagePath.OfCopy(full) ?? full;
    }

    private JsonObject SetBreakpoints(JsonObject a)
    {
        var source = IdOf(a["source"] as JsonObject ?? throw new ArgumentException("setBreakpoints needs a source"))
            ?? throw new ArgumentException("setBreakpoints needs the path of a source");
        var requested = a["breakpoints"] is JsonArray list
            ? list.Select(b => (Line: b!["line"]!.GetValue<int>(), Condition: b["condition"]?.GetValue<string>(), Hits: b["hitCondition"]?.GetValue<string>())).ToList()
            : a["lines"] is JsonArray l ? l.Select(x => (Line: x!.GetValue<int>(), Condition: (string?)null, Hits: (string?)null)).ToList() : [];
        // A line on which a node of a flow is written stops where an item enters the node, and not where the line is evaluated.
        var nodeLines = NodeLines(source);
        var nodes = requested.Where(r => nodeLines.Contains(r.Line)).ToList();
        _debugger?.SetBreakpoints(source, requested.Where(r => !nodeLines.Contains(r.Line)).Select(r => r.Line));
        _debugger?.SetFlowLineBreakpoints(source, nodes.Select(r => FlowBreakpoint.AtLine(source, r.Line, r.Condition, r.Hits)));
        return new JsonObject
        {
            ["breakpoints"] = new JsonArray([..requested.Select(r => (JsonNode)(nodeLines.Contains(r.Line)
                    && FlowBreakpoint.AtLine(source, r.Line, r.Condition, r.Hits).Problem is { } problem
                ? new JsonObject { ["verified"] = false, ["line"] = r.Line, ["message"] = problem }
                : r.Condition is null && r.Hits is null || nodeLines.Contains(r.Line)
                ? new JsonObject { ["verified"] = true, ["line"] = r.Line }
                : new JsonObject { ["verified"] = false, ["line"] = r.Line, ["message"] = "A condition or hit count works on the line of a node of a flow, not on other lines" }))]),
        };
    }

    private JsonObject SetFunctionBreakpoints(JsonObject a)
    {
        var requested = (a["breakpoints"] as JsonArray ?? [])
            .Select(b => FlowBreakpoint.Named(b!["name"]!.GetValue<string>(), b["condition"]?.GetValue<string>(), b["hitCondition"]?.GetValue<string>()))
            .ToList();
        _debugger?.SetFlowBreakpoints(requested.OfType<FlowBreakpoint>());
        return new JsonObject
        {
            ["breakpoints"] = new JsonArray([..requested.Select(r => (JsonNode)(r is null
                ? new JsonObject { ["verified"] = false, ["message"] = "A function breakpoint names a node of a flow, as flow:name/node, or flow:name/node!error" }
                : r.Problem is { } problem
                    ? new JsonObject { ["verified"] = false, ["message"] = problem }
                    : new JsonObject { ["verified"] = true }))]),
        };
    }

    // --- looking at what is stopped ---

    private JsonObject Scopes(JsonObject a)
    {
        var scopes = new JsonArray();
        var entered = EntryOf(a);
        if (entered is { } entry)
        {
            scopes.Add(new JsonObject
            {
                ["name"] = "Locals", ["variablesReference"] = Reference(() => entry.Frame.LocalValues()), ["expensive"] = false,
            });
            if (entry.Pid is { } pid)
                scopes.Add(new JsonObject
                {
                    ["name"] = $"Process {pid}", ["variablesReference"] = Reference(() => ProcessDetails(pid)), ["expensive"] = false,
                });
        }
        if (HasFlows())
            scopes.Add(new JsonObject { ["name"] = "Flows", ["variablesReference"] = Raw(FlowVariables), ["expensive"] = false });
        return new JsonObject { ["scopes"] = scopes };
    }

    // What the process is: for the one that is stopped, all that process-info says, and its mailbox. A process that is
    // waiting is not stopped, and is not safe to ask, so there is only what is known of it from outside.
    private IReadOnlyList<(string Name, SExprBase Value)> ProcessDetails(long pid)
    {
        if (_stop?.Process is { } process && process.Pid == pid) return process.Details;
        var thread = _debugger?.Threads().FirstOrDefault(t => t.Pid == pid);
        return [("pid", new IntValue(pid)), ("thread", new StringValue(thread?.Name ?? $"process {pid}"))];
    }

    private (DebugFrame Frame, long? Pid)? EntryOf(JsonObject a) =>
        a["frameId"]?.GetValue<int>() is { } id && id >= 1 && id <= _frames.Count ? _frames[id - 1] : null;

    private DebugFrame? FrameOf(JsonObject a) => EntryOf(a)?.Frame;

    private int Reference(Func<IReadOnlyList<(string Name, SExprBase Value)>> children) =>
        Raw(() => [..children().Select(c => Variable(c.Name, c.Value))]);

    // A reference to variables that are made as they are asked for, and are already in the form that is sent.
    private int Raw(Func<JsonArray> variables)
    {
        _references.Add(variables);
        return _references.Count;
    }

    private JsonObject Variables(JsonObject a)
    {
        var id = a["variablesReference"]!.GetValue<int>();
        return new JsonObject { ["variables"] = id >= 1 && id <= _references.Count ? _references[id - 1]() : [] };
    }

    private JsonObject Variable(string name, SExprBase value)
    {
        var variable = new JsonObject { ["name"] = name, ["value"] = Blame.Shown(value), ["type"] = Inspect.TypeOf(value) };
        if (Inspect.Children(value) is { } children) variable["variablesReference"] = Reference(() => children);
        else variable["variablesReference"] = 0;
        return variable;
    }

    private static string Cut(string text) => text.Length <= 300 ? text : text[..300] + "…";

    private JsonObject Evaluate(JsonObject a)
    {
        var evaluator = _evaluator ?? throw new InvalidOperationException("There is no program");
        var frame = FrameOf(a);
        var code = (frame?.Reader ?? Readers.Lispish).ReadOne(a["expression"]!.GetValue<string>());
        var result = frame is not null
            ? frame.Evaluate(evaluator, code)
            : evaluator.Eval(code);
        // A name is only looked at, as a hover does. Reading a lazy sequence that the stopped code is in the middle of
        // producing would wait for that code for ever.
        var reply = new JsonObject { ["result"] = code is Symbol ? Blame.Shown(result) : Cut(result.ToSyntax()) };
        reply["variablesReference"] = Inspect.Children(result) is { } children ? Reference(() => children) : 0;
        return reply;
    }

    // --- sending ---

    private void Respond(JsonNode request, bool success, JsonObject? body, string? message = null)
    {
        var response = new JsonObject
        {
            ["type"] = "response", ["request_seq"] = request["seq"]!.GetValue<int>(),
            ["command"] = request["command"]!.GetValue<string>(), ["success"] = success,
        };
        if (message is not null) response["message"] = message;
        if (body is not null) response["body"] = body;
        Write(response);
    }

    private void Send(string name, JsonObject? body = null)
    {
        var message = new JsonObject { ["type"] = "event", ["event"] = name };
        if (body is not null) message["body"] = body;
        Write(message);
    }

    private void Write(JsonObject message)
    {
        lock (_writing)
        {
            message["seq"] = ++_seq;
            rpc.Write(message);
        }
    }

    internal void Output(string category, string text) =>
        Send("output", new JsonObject { ["category"] = category, ["output"] = text });

    private sealed class EventWriter(Adapter adapter, string category) : TextWriter
    {
        private readonly StringBuilder _line = new();
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            _line.Append(value);
            if (value == '\n') Flush();
        }

        public override void Write(string? value)
        {
            foreach (var c in value ?? "") Write(c);
        }

        public override void Flush()
        {
            if (_line.Length == 0) return;
            var text = _line.ToString();
            _line.Clear();
            adapter.Output(category, text);
        }
    }
}
