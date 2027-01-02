namespace Lispish;

// Processes: (spawn function argument...) starts one and gives its pid, (send pid message) puts a message in its mailbox,
// (self) is the pid of the process running, and receive, which the core library makes, waits for a message that one of its clauses
// matches. They are spread over one thread per core, so processes can run at the same time. Those on one thread take turns
// where they wait.
public sealed partial class Evaluator
{
    // The longest that a timer waits, in milliseconds, which is a little under 50 days.
    private const long MaxWait = 4_294_967_294;

    private ProcessSystem? _processes;

    private ProcessSystem Processes
    {
        get
        {
            ThrowIfDisposed();
            return LazyInitializer.EnsureInitialized(ref _processes, () => new ProcessSystem(this, _processThreads))!;
        }
    }

    private int _processThreads = System.Environment.ProcessorCount;

    // What a debugger shows of the process that is running, or null if the code is not in one.
    internal DebugProcess? DebugProcess()
    {
        if (ProcessSystem.Current is not { } process) return null;
        var entries = ProcessSystem.Entries(process).Select(e => (((KeywordValue)e.Item1).Name, e.Item2)).ToList();
        entries.Add(("mailbox", new List([.. process.Mailbox.Snapshot()])));
        var status = entries.First(e => e.Name == "status").Item2 is KeywordValue k ? k.Name : "running";
        return new DebugProcess(process.Pid.Id, process.Name, status, entries)
        {
            OnProcessThread = process.Mailbox.Scheduler.IsCurrent,
        };
    }

    internal string? ProcessName(long pid) => _processes?.NameOf(pid);

    /// <summary>
    /// What is told of a process that ended with an error, which is also its reason for ending. It is written to
    /// standard error unless this is set. It is called on the thread of the process, so two
    /// calls can run at once.
    /// </summary>
    public Action<PidValue, Exception> ProcessCrashed { get; set; } = (pid, error) =>
        Console.Error.WriteLine($"Process {pid.ToSyntax()} crashed:\n{DiagnosticRenderer.Render(error, DiagnosticRenderer.ColorsStandardError)}");

    /// <summary>What spawn, spawn-link and spawn-monitor do about an argument, or a variable its function uses, that is not immutable. Warn unless this says.</summary>
    public SharingCheck SharingCheck { get; set; } = SharingCheck.Warn;

    /// <summary>What is told of a mutable thing that spawn shares. It is written to standard error unless this is set.</summary>
    public Action<string> SharingWarning { get; set; } = message => Console.Error.WriteLine("Warning: " + message);

    // Looks at what a new process is given, and what its function holds, and says of each that could be changed by two
    // processes at once. Strict makes the first an error, so that the process is not started.
    private void CheckSharing(string start, SExprBase function, IReadOnlyList<SExprBase> args)
    {
        if (SharingCheck == SharingCheck.Off) return;
        var problems = new System.Collections.Generic.List<string>();
        for (var i = 1; i < args.Count; i++)
            if (!IsImmutable(args[i]))
                problems.Add($"{start}: argument {i} is not immutable, so the new process shares it: {args[i].ToSyntax()}");
        if (IsLookup(Unheld(function)) && !IsImmutable(Unheld(function)))
            problems.Add($"{start}: the function is not immutable, so the new process shares it: {function.ToSyntax()}");
        if (function is ClosureValue closure)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var form in closure.Body) NamesIn(form, used);
            foreach (var (name, value) in closure.Environment.Captured())
                if (used.Contains(name) && !IsImmutable(value))
                    problems.Add($"{start}: the function uses `{name}`, which is not immutable, so the new process shares it: {value.ToSyntax()}");
        }

        if (problems.Count == 0) return;
        if (SharingCheck == SharingCheck.Strict) throw new EvalException(problems[0], default);
        foreach (var problem in problems) SharingWarning(problem);
    }

    // Every name written in a form, whether or not it is a variable there: enough to leave out what a function cannot use.
    internal static void NamesIn(SExprBase form, HashSet<string> names) =>
        ReaderFunction.EachSymbol(form, symbol => names.Add(symbol.Name));

    /// <summary>How many threads run the processes, which is one per core unless this says. Set it before the first process starts.</summary>
    public int ProcessThreads
    {
        get => _processThreads;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            if (_processes is not null) throw new InvalidOperationException("ProcessThreads cannot be changed once a process has started");
            _processThreads = value;
        }
    }

    /// <summary>Ends every process, and the threads that run them, for a program that is finished with them.</summary>
    public void StopProcesses() => _processes?.Stop();

    internal void ReportCrash(PidValue pid, Exception error)
    {
        try
        {
            ProcessCrashed(pid, error);
        }
        catch (Exception)
        {
            // A handler that fails must not stop the process from ending.
        }
    }

    // The process that a pid is of. A pid that no process of this evaluator made, such as the one that stands for the host
    // in an exit signal that it sent, is of none.
    private static LispishProcess TargetOf(PidValue pid) =>
        pid.Target ?? throw new EvalException($"{pid.ToSyntax()} is not a process that can be linked or monitored", default);

    // The process that the code running is part of, for what only a process can do.
    private static LispishProcess Self(string name) =>
        ProcessSystem.Current ?? throw NotInProcess(name);

    private static EvalException NotInProcess(string name) => new($"{name}: not in a process", default)
    {
        Explain = _ => new Diagnostic("Not in a process")
        {
            Primary = new Label(default, $"{name} only works in a process"),
            Hint = name == "exit"
                ? "exit ends a process, which is code run by spawn. To end the program, use (System.Environment:Exit 1)."
                : $"Only code run by spawn is a process. Call {name} from inside the function that spawn is given."
        }
    };

    // A spawn knows where it was called, which is where an error in the process is shown if it has no place of its own,
    // and how, so that what the function says of an argument is shown where it was written.
    private void DefineSpawn(
        string name, Func<IReadOnlyList<SExprBase>, SourcePosition, List?, SExprBase> body, Parameter[] signature,
        string doc)
    {
        SExprBase Guarded(IReadOnlyList<SExprBase> args, SourcePosition at, List? call)
        {
            RefuseInTransaction(name, at);
            return body(args, at, call);
        }

        _core.Define(name, new BuiltinFunction(name, (args, at) => Guarded(args, at, null))
        {
            Signature = new CallSignature(name, signature), Doc = doc, Start = Guarded
        });
    }

    // A message sent in a transaction is delivered when it commits. It is copied where it is sent.
    private static void Post(LispishProcess to, SExprBase message)
    {
        var copy = MessageCopy.Of(message);
        if (Transaction.Current is { } transaction) Hold(transaction, to, copy);
        else to.Mailbox.Post(copy);

        // Apart, so that a send outside a transaction makes no closure.
        static void Hold(Transaction transaction, LispishProcess to, SExprBase copy) =>
            transaction.Sends.Add(() => to.Mailbox.Post(copy));
    }

    // (spawn f a b) calls f as (f a b) would.
    private static List? Spawned(List? call) => call is { Count: > 1 } ? new List(call.Skip(1).ToArray()) : null;

    internal static ServerDefinition? ServerOf(SExprBase function) => FunctionOfServer(function)?.Server.Value;

    private static ClosureValue? FunctionOfServer(SExprBase function) =>
        function as ClosureValue ?? (function as BuiltinFunction)?.Async;

    // What defserver is made of.
    private void DefineServers()
    {
        DefineBuiltin("%server-definition", args => new ServerDefinition(((StringValue)args[0]).Value, Module: "", Ran: true,
            Read: () => ReplyClause.In((List)args[1], name => TypeWithoutRunning(name) ?? TypeExpr.Any,
                name => ConstraintNamedBy(name, _global))));
        DefineBuiltin("%server-mark", args =>
        {
            if (FunctionOfServer(args[0]) is { } function) function.Server = new((ServerDefinition)args[1]);
            return args[0];
        });
        // A server that is run by a function that calls it is tagged as it starts.
        DefineBuiltin("%server-enter", args =>
        {
            if (ProcessSystem.Current is { } process) process.Pid.Server = (ServerDefinition)args[0];
            return NilValue.Instance;
        });
    }

    private void DefineProcesses()
    {
        DefineServers();
        DefineSpawn("spawn", (args, at, call) =>
        {
            RequireFunction("spawn", args);
            CheckSharing("spawn", args[0], args);
            return Processes.Spawn(args[0], [.. args.Skip(1)], startedAt: at, call: Spawned(call));
        },
            signature: ["f", "& args"], doc: "Starts a process that calls f with the arguments, and gives its pid at once.");

        // (sharing-check) is :off, :warn or :strict; (sharing-check :strict) sets it.
        DefineBuiltin("sharing-check", args =>
        {
            if (args.Count > 1) throw EvalException.Misused("sharing-check takes at most one argument");
            if (args.Count == 1)
                SharingCheck = args[0] is KeywordValue setting && Choices.SharingModes.Has(setting)
                    ? Enum.Parse<SharingCheck>(setting.Name, ignoreCase: true)
                    : throw UnknownChoice("sharing-check", "mode", Choices.SharingModes, args[0], Spot.Arg(0));
            return new KeywordValue(SharingCheck.ToString().ToLowerInvariant());
        },
            signature: [(Parameter)"[mode]" with { Type = Choices.SharingModes }], doc: "Gives how spawn, spawn-link and spawn-monitor treat a mutable argument or variable that they would share: :off, :warn or :strict. With a mode, sets it. It is :warn to begin with.");

        DefineBuiltin("%in-process?", _ => Boolean(ProcessSystem.Current is not null));

        DefineBuiltin("self", args =>
            args.Count == 0
                ? Self("self").Pid
                : throw EvalException.Misused("self expects no arguments"),
            signature: [], doc: "The pid of the process that runs it. It is an error outside a process.");

        DefineBuiltin("send", (args, at) =>
        {
            if (args is [AgentCell agent, _, ..]) return SendToAgent(agent, args, "send", at);
            if (args is not [var to, var message])
                throw EvalException.Misused("send expects (send pid message), or a name in place of the pid");
            if (to is not (PidValue or KeywordValue))
                throw NotA(0, "send", "a pid or a registered name", to, to is NilValue
                    ? "whereis gives nil when nothing is registered under a name."
                    : "Give the pid that spawn returned, or the keyword a process is registered as.");
            var target = to is KeywordValue name ? Processes.WhereIs(name.Name) : ((PidValue)to).Target;
            if (target is not null) Post(target, message);
            return message;
        },
            signature: ["pid", "message", "& args"], doc: "Puts a message in the mailbox of a process, which may be given by its registered name instead of its pid, and gives the message. With an agent, the message is a function f, and (f value args...) is put in the agent, after the actions sent before, and gives the agent.");

        // Names: (register :name pid) lets anything send to :name, until the process ends.
        DefineEffect("register", args =>
        {
            if (args.Count != 2) throw EvalException.Misused("register expects (register :name pid)");
            var name = args[0] as KeywordValue ?? throw NotA(0, "register", "a keyword", args[0], "A name is a keyword, such as :logger.");
            var pid = ThePid("register", args, 1);
            Processes.Register(name.Name, TargetOf(pid));
            return Boolean(true);
        },
            signature: ["name", "pid"], doc: "Lets anything send to the keyword name, until the process ends.");

        DefineEffect("unregister", args =>
            Boolean(Processes.Unregister(TheName("unregister", args, "unregister expects (unregister :name)"))),
            signature: ["name"], doc: "Takes away a registered name, and says whether there was one.");

        DefineBuiltin("whereis", args =>
            Processes.WhereIs(TheName("whereis", args, "whereis expects (whereis :name)"))?.Pid ?? (SExprBase)NilValue.Instance,
            signature: ["name"], doc: "The pid registered under the keyword name, or nil if there is none.");

        DefineBuiltin("registered", args =>
            args.Count == 0
                ? new List([.. Processes.Registered().Select(n => (SExprBase)new KeywordValue(n))])
                : throw EvalException.Misused("registered expects no arguments"),
            signature: [], doc: "A list of the names that are registered.");

        DefineBuiltin("pid?", args => Boolean(args is [PidValue]),
            signature: ["x"], doc: "True if x is a pid.");

        DefineBuiltin("process-alive?", args =>
            Boolean(OnePid("process-alive?", args).Target is { Reason: null }),
            signature: ["pid"], doc: "True if the process has not ended.");

        DefineBuiltin("exit-reason", args =>
            OnePid("exit-reason", args).Target?.Reason ?? NilValue.Instance,
            signature: ["pid"], doc: "Why the process ended, which is nil while it runs.");

        // A task that gives the reason a process ended, which is at once if it has.
        DefineBuiltin("wait-exit", args =>
            OnePid("wait-exit", args).Target is { } process ? FromDotNet(process.Exited) : throw new EvalException("wait-exit expects a pid", default),
            signature: ["pid"], doc: "Gives a task for the reason the process ended, which is at once if it has.");

        // What receive is made of: a task that gives the first message the function accepts, or receive-timeout? when
        // none came in the given milliseconds.
        DefineBuiltin("receive-message", args =>
        {
            RefuseWaitInTransaction("receive-message");
            if (args is not [var accept, var timeout])
                throw EvalException.Misused("receive-message expects (receive-message accept milliseconds)");
            if (timeout is not (NilValue or IntValue { Value: >= 0 }))
                throw EvalException.Blaming(
                    $"receive: after expects a number of milliseconds, 0 or more, got {timeout.ToSyntax()}",
                    new Blame(1, "receive", "a number of milliseconds, 0 or more", timeout) { Sort = "form" });
            var process = ProcessSystem.Current ?? throw new EvalException("receive: not in a process", default);
            process.CheckDoom();
            long? milliseconds = timeout is IntValue n
                ? n.Value > MaxWait ? throw new EvalException("receive: after is too long to wait, as a timer counts up to 49 days", default)
                : n.Value
                : null;
            return FromDotNet(process.Mailbox.Receive(accept, milliseconds));
        },
            signature: ["accept", "milliseconds"], doc: "What receive is made of: gives a task for the first message that the function accept takes, or receive-timeout? if none came in the milliseconds, or nil for no limit.");

        DefineSpawn("spawn-link", (args, at, call) =>
        {
            RequireFunction("spawn-link", args);
            Self("spawn-link");
            CheckSharing("spawn-link", args[0], args);
            return Processes.Spawn(args[0], [.. args.Skip(1)], link: true, startedAt: at, call: Spawned(call));
        },
            signature: ["f", "& args"], doc: "Starts a process that is linked to the one that runs it, and gives its pid.");

        DefineSpawn("spawn-monitor", (args, at, call) =>
        {
            RequireFunction("spawn-monitor", args);
            Self("spawn-monitor");
            CheckSharing("spawn-monitor", args[0], args);
            var reference = Processes.NewRef();
            var pid = Processes.Spawn(args[0], [.. args.Skip(1)], monitor: reference, startedAt: at, call: Spawned(call));
            return new List([pid, reference]);
        },
            signature: ["f", "& args"], doc: "Starts a process that the one that runs it monitors, and gives a list of its pid and the ref of the monitor.");

        DefineEffect("link", args =>
        {
            var pid = OnePid("link", args);
            var self = Self("link");
            Processes.Link(self, TargetOf(pid));
            return Boolean(true);
        },
            signature: ["pid"], doc: "Links the process that runs it to another. When either ends for any reason but :normal, the other ends too, unless it traps exits.");

        DefineEffect("unlink", args =>
        {
            var pid = OnePid("unlink", args);
            var self = Self("unlink");
            if (pid.Target is { } other) Processes.Unlink(self, other);
            return Boolean(true);
        },
            signature: ["pid"], doc: "Undoes a link.");

        DefineEffect("monitor", args =>
        {
            var pid = OnePid("monitor", args);
            var self = Self("monitor");
            return Processes.Monitor(self, TargetOf(pid));
        },
            signature: ["pid"], doc: "Gives a ref, and when the process ends the one that monitors it gets (:down ref pid reason).");

        DefineEffect("demonitor", args =>
        {
            if (args.Count != 1) throw EvalException.Misused("demonitor expects a ref");
            var reference = args[0] as RefValue
                ?? throw NotA(0, "demonitor", "a ref", args[0], "monitor gives the ref to pass here.");
            var self = Self("demonitor");
            Processes.Demonitor(self, reference);
            return Boolean(true);
        },
            signature: ["ref"], doc: "Stops a monitor.");

        DefineEffect("trap-exit", args =>
        {
            var self = Self("trap-exit");
            if (args is not [BooleanValue flag]) throw EvalException.Misused("trap-exit expects true or false");
            return Boolean(ProcessSystem.TrapExits(self, flag.Value));
        },
            signature: ["flag"], doc: "With true, an exit signal that would have ended the process is a message, (:exit pid reason), instead. Gives what it was before.");

        // (exit reason) ends the process that runs it, and (exit pid reason) sends an exit signal to a process.
        DefineEffect("exit", args =>
        {
            switch (args)
            {
                case [var reason]:
                    Self("exit");
                    throw new ProcessExit(reason);
                case [PidValue pid, var reason]:
                    if (ProcessSystem.Current?.Pid == pid) throw new ProcessExit(reason);
                    Processes.Exit(pid, reason);
                    return Boolean(true);
                case [var other, _]:
                    throw NotA(0, "exit", "a pid", other, "With two arguments, the first is the process to stop: (exit pid reason).");
                default:
                    throw EvalException.Misused("exit expects (exit reason) or (exit pid reason)");
            }
        },
            signature: ["[pid]", "reason"], doc: "With a reason, ends the process that runs it with that reason, which is not an error. With a pid first, sends an exit signal to that process.");

        // Groups: (group-join :name [pid]) makes a process one of the members of a group, which it is until it leaves or
        // ends, (group-send :name message) sends to every member and says how many, and (group-members :name) lists them.
        DefineEffect("group-join", args =>
        {
            if (args.Count is < 1 or > 2) throw EvalException.Misused("group-join expects (group-join :group [pid])");
            var group = args[0] as KeywordValue
                ?? throw NotA(0, "group-join", "a keyword", args[0], "A group is named by a keyword, such as :workers.");
            if (args.Count == 2) ThePid("group-join", args, 1);
            Processes.Join(group.Name, args.Count == 2 ? TargetOf((PidValue)args[1]) : Self("group-join"));
            return Boolean(true);
        },
            signature: ["group", "[pid]"], doc: "Makes a process, by default the one that runs it, a member of a group named by a keyword, until it leaves or ends.");

        DefineEffect("group-leave", args =>
        {
            if (args.Count is < 1 or > 2) throw EvalException.Misused("group-leave expects (group-leave :group [pid])");
            var group = args[0] as KeywordValue
                ?? throw NotA(0, "group-leave", "a keyword", args[0], "A group is named by a keyword, such as :workers.");
            if (args.Count == 2) ThePid("group-leave", args, 1);
            Processes.Leave(group.Name, args.Count == 2 ? TargetOf((PidValue)args[1]) : Self("group-leave"));
            return Boolean(true);
        },
            signature: ["group", "[pid]"], doc: "Takes a process, by default the one that runs it, out of a group.");

        DefineBuiltin("group-members", args =>
            new List([.. Processes.Members(TheName("group-members", args, "group-members expects (group-members :group)"))
                .Select(m => (SExprBase)m.Pid)]),
            signature: ["group"], doc: "A list of the pids in a group.");

        DefineBuiltin("groups", args =>
            args.Count == 0
                ? new List([.. Processes.Groups().Select(g => (SExprBase)new KeywordValue(g))])
                : throw EvalException.Misused("groups expects no arguments"),
            signature: [], doc: "A list of the names of the groups.");

        DefineBuiltin("group-send", args =>
        {
            if (args.Count != 2) throw EvalException.Misused("group-send expects (group-send :group message)");
            var group = args[0] as KeywordValue
                ?? throw NotA(0, "group-send", "a keyword", args[0], "A group is named by a keyword, such as :workers.");
            var message = args[1];
            var members = Processes.Members(group.Name);
            foreach (var member in members) Post(member, message);
            return new IntValue(members.Length);
        },
            signature: ["group", "message"], doc: "Sends a message to every member of a group, and gives how many there were.");

        // What there is to know of the processes: (processes) are the pids alive, (process-info pid) is a task of a dict
        // of what is known of one, and (process-mailbox pid) is a task of the messages that are waiting in its mailbox.
        DefineBuiltin("processes", args =>
            args.Count == 0
                ? new List([.. Processes.Alive()])
                : throw EvalException.Misused("processes expects no arguments"),
            signature: [], doc: "A list of the pids of the processes alive.");

        DefineBuiltin("process-info", args =>
            FromDotNet(Processes.Inspect(TargetOf(OnePid("process-info", args)), messages: false)),
            signature: ["pid"], doc: "Gives a task for what is known of a process.");

        DefineBuiltin("process-mailbox", args =>
            FromDotNet(Processes.Inspect(TargetOf(OnePid("process-mailbox", args)), messages: true)),
            signature: ["pid"], doc: "Gives a task for the messages waiting in the mailbox of a process.");

        // The process that started the one running, or nil if the host did.
        DefineBuiltin("parent", args =>
            args.Count == 0
                ? Self("parent").Parent ?? (SExprBase)NilValue.Instance
                : throw EvalException.Misused("parent expects no arguments"),
            signature: [], doc: "The pid of the process that started the one that runs it, or nil if the host did.");

        DefineBuiltin("ref?", args => Boolean(args is [RefValue]),
            signature: ["x"], doc: "True if x is a ref, such as a monitor gives.");

        DefineBuiltin("receive-timeout?", args => Boolean(args is [ReceiveTimeout]),
            signature: ["x"], doc: "True if x is what receive-message gives when no message came in time.");
    }
}

/// <summary>What spawn, spawn-link and spawn-monitor do about a mutable argument, or a variable its function uses.</summary>
public enum SharingCheck
{
    /// <summary>Nothing is said.</summary>
    Off,

    /// <summary>It is told to <see cref="Evaluator.SharingWarning"/>, and the process starts.</summary>
    Warn,

    /// <summary>It is an error, and the process does not start.</summary>
    Strict
}
