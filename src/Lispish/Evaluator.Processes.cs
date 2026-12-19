namespace Lispish;

// Processes: (spawn function argument...) starts one and gives its pid, (send pid message) puts a message in its mailbox,
// (self) is the pid of the process running, and receive, which core.lsp makes, waits for a message that one of its clauses
// matches. They all run on one thread, so they never run at the same time, and take turns where they wait.
public sealed partial class Evaluator
{
    // The longest that a timer waits, in milliseconds, which is a little under 50 days.
    private const long MaxWait = 4_294_967_294;

    private ProcessSystem? _processes;

    private ProcessSystem Processes => LazyInitializer.EnsureInitialized(ref _processes, () => new ProcessSystem(this, _processThreads))!;

    private int _processThreads = 1;

    /// <summary>
    /// What is told of a process that ended with an error, which is also its reason for ending. It is written to
    /// standard error unless this is set. It is called on the thread that runs the processes.
    /// </summary>
    public Action<PidValue, Exception> ProcessCrashed { get; set; } = (pid, error) =>
        Console.Error.WriteLine($"Process {pid.ToSyntax()} crashed:\n{DiagnosticRenderer.Render(error, DiagnosticRenderer.ColorsStandardError)}");

    /// <summary>What spawn does about an argument, or a variable its function uses, that is not immutable. Warn unless this says.</summary>
    public SharingCheck SharingCheck { get; set; } = SharingCheck.Warn;

    /// <summary>What is told of a mutable thing that spawn shares. It is written to standard error unless this is set.</summary>
    public Action<string> SharingWarning { get; set; } = message => Console.Error.WriteLine("Warning: " + message);

    // Looks at what a new process is given, and what its function holds, and says of each that could be changed by two
    // processes at once. Strict makes the first an error, so that the process is not started.
    private void CheckSharing(SExprBase function, IReadOnlyList<SExprBase> args)
    {
        if (SharingCheck == SharingCheck.Off) return;
        var problems = new System.Collections.Generic.List<string>();
        for (var i = 1; i < args.Count; i++)
            if (!IsImmutable(args[i]))
                problems.Add($"spawn: argument {i} is not immutable, so the new process shares it: {args[i].ToSyntax()}");
        if (function is ClosureValue closure)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var form in closure.Body) NamesIn(form, used);
            foreach (var (name, value) in closure.Environment.Captured())
                if (used.Contains(name) && !IsImmutable(value))
                    problems.Add($"spawn: the function uses `{name}`, which is not immutable, so the new process shares it: {value.ToSyntax()}");
        }

        if (problems.Count == 0) return;
        if (SharingCheck == SharingCheck.Strict) throw new EvalException(problems[0], default);
        foreach (var problem in problems) SharingWarning(problem);
    }

    // Every name written in a form, whether or not it is a variable there: enough to leave out what a function cannot use.
    private static void NamesIn(SExprBase form, HashSet<string> names)
    {
        switch (form)
        {
            case Symbol symbol: names.Add(symbol.Name); break;
            case List list: foreach (var item in list) NamesIn(item, names); break;
            case VectorValue vector: foreach (var item in vector.Items) NamesIn(item, names); break;
            case SetValue set: foreach (var item in set.Items) NamesIn(item, names); break;
            case MapValue map: foreach (var (key, value) in map.Items) { NamesIn(key, names); NamesIn(value, names); } break;
        }
    }

    /// <summary>How many threads run the processes, which is one unless this says. Set it before the first process starts.</summary>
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

    /// <summary>Ends every process, and the thread that runs them, for a program that is finished with them.</summary>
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
        ProcessSystem.Current ?? throw new EvalException($"{name}: not in a process", default);

    private void DefineProcesses()
    {
        DefineBuiltin("spawn", args =>
        {
            if (args.Count == 0 || args[0] is not (BuiltinFunction or ClosureValue or GenericFunction))
                throw new EvalException("spawn expects (spawn function argument...)", default);
            CheckSharing(args[0], args);
            return Processes.Spawn(args[0], [.. args.Skip(1)]);
        });

        // (sharing-check) is :off, :warn or :strict; (sharing-check :strict) sets it.
        DefineBuiltin("sharing-check", args =>
        {
            if (args.Count > 1) throw new EvalException("sharing-check takes at most one argument", default);
            if (args.Count == 1)
                SharingCheck = args[0] is KeywordValue { Name: "off" or "warn" or "strict" } setting
                    ? Enum.Parse<SharingCheck>(setting.Name, ignoreCase: true)
                    : throw new EvalException($"sharing-check: expected :off, :warn or :strict, got {args[0].ToSyntax()}", default);
            return new KeywordValue(SharingCheck.ToString().ToLowerInvariant());
        });

        DefineBuiltin("self", args =>
            args.Count == 0
                ? ProcessSystem.Current?.Pid ?? throw new EvalException("self: not in a process", default)
                : throw new EvalException("self expects no arguments", default));

        DefineBuiltin("send", args =>
        {
            if (args is not [var to, var message] || to is not (PidValue or KeywordValue))
                throw new EvalException("send expects (send pid message), or a name in place of the pid", default);
            var target = to is KeywordValue name ? Processes.WhereIs(name.Name) : ((PidValue)to).Target;
            target?.Mailbox.Post(MessageCopy.Of(message));
            return message;
        });

        // Names: (register :name pid) lets anything send to :name, until the process ends.
        DefineBuiltin("register", args =>
        {
            if (args is not [KeywordValue name, PidValue pid])
                throw new EvalException("register expects (register :name pid)", default);
            Processes.Register(name.Name, TargetOf(pid));
            return Boolean(true);
        });

        DefineBuiltin("unregister", args =>
            args is [KeywordValue name]
                ? Boolean(Processes.Unregister(name.Name))
                : throw new EvalException("unregister expects (unregister :name)", default));

        DefineBuiltin("whereis", args =>
            args is [KeywordValue name]
                ? Processes.WhereIs(name.Name)?.Pid ?? (SExprBase)NilValue.Instance
                : throw new EvalException("whereis expects (whereis :name)", default));

        DefineBuiltin("registered", args =>
            args.Count == 0
                ? new List([.. Processes.Registered().Select(n => (SExprBase)new KeywordValue(n))])
                : throw new EvalException("registered expects no arguments", default));

        DefineBuiltin("pid?", args => Boolean(args is [PidValue]));

        DefineBuiltin("process-alive?", args =>
            args is [PidValue pid] ? Boolean(pid.Target is { Reason: null }) : throw new EvalException("process-alive? expects a pid", default));

        DefineBuiltin("exit-reason", args =>
            args is [PidValue pid] ? pid.Target?.Reason ?? NilValue.Instance : throw new EvalException("exit-reason expects a pid", default));

        // A task that gives the reason a process ended, which is at once if it has.
        DefineBuiltin("wait-exit", args =>
            args is [PidValue { Target: { } process }] ? FromDotNet(process.Exited) : throw new EvalException("wait-exit expects a pid", default));

        // What receive is made of: a task that gives the first message the function accepts, or receive-timeout? when
        // none came in the given milliseconds.
        DefineBuiltin("receive-message", args =>
        {
            if (args is not [var accept, var timeout] || timeout is not (NilValue or IntValue))
                throw new EvalException("receive-message expects (receive-message accept milliseconds)", default);
            var process = ProcessSystem.Current ?? throw new EvalException("receive: not in a process", default);
            process.CheckDoom();
            long? milliseconds = timeout is IntValue n
                ? n.Value < 0 ? throw new EvalException("receive: after expects a number of milliseconds that is not negative", default)
                : n.Value > MaxWait ? throw new EvalException("receive: after is too long to wait, as a timer counts up to 49 days", default)
                : n.Value
                : null;
            return FromDotNet(process.Mailbox.Receive(accept, milliseconds));
        });

        DefineBuiltin("spawn-link", args =>
        {
            if (args.Count == 0 || args[0] is not (BuiltinFunction or ClosureValue or GenericFunction))
                throw new EvalException("spawn-link expects (spawn-link function argument...)", default);
            Self("spawn-link");
            return Processes.Spawn(args[0], [.. args.Skip(1)], link: true);
        });

        DefineBuiltin("spawn-monitor", args =>
        {
            if (args.Count == 0 || args[0] is not (BuiltinFunction or ClosureValue or GenericFunction))
                throw new EvalException("spawn-monitor expects (spawn-monitor function argument...)", default);
            Self("spawn-monitor");
            var reference = Processes.NewRef();
            var pid = Processes.Spawn(args[0], [.. args.Skip(1)], monitor: reference);
            return new List([pid, reference]);
        });

        DefineBuiltin("link", args =>
        {
            if (args is not [PidValue pid]) throw new EvalException("link expects a pid", default);
            var self = Self("link");
            Processes.Link(self, TargetOf(pid));
            return Boolean(true);
        });

        DefineBuiltin("unlink", args =>
        {
            if (args is not [PidValue pid]) throw new EvalException("unlink expects a pid", default);
            var self = Self("unlink");
            if (pid.Target is { } other) Processes.Unlink(self, other);
            return Boolean(true);
        });

        DefineBuiltin("monitor", args =>
        {
            if (args is not [PidValue pid]) throw new EvalException("monitor expects a pid", default);
            var self = Self("monitor");
            return Processes.Monitor(self, TargetOf(pid));
        });

        DefineBuiltin("demonitor", args =>
        {
            if (args is not [RefValue reference]) throw new EvalException("demonitor expects a ref", default);
            var self = Self("demonitor");
            Processes.Demonitor(self, reference);
            return Boolean(true);
        });

        DefineBuiltin("trap-exit", args =>
        {
            var self = Self("trap-exit");
            if (args is not [var flag]) throw new EvalException("trap-exit expects true or false", default);
            return Boolean(ProcessSystem.TrapExits(self, IsTruthy(flag)));
        });

        // (exit reason) ends the process that runs it, and (exit pid reason) sends an exit signal to a process.
        DefineBuiltin("exit", args =>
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
                default:
                    throw new EvalException("exit expects (exit reason) or (exit pid reason)", default);
            }
        });

        // Groups: (group-join :name [pid]) makes a process one of the members of a group, which it is until it leaves or
        // ends, (group-send :name message) sends to every member and says how many, and (group-members :name) lists them.
        DefineBuiltin("group-join", args =>
        {
            if (args is not [KeywordValue group, ..] || args.Count > 2 || args.Count == 2 && args[1] is not PidValue)
                throw new EvalException("group-join expects (group-join :group [pid])", default);
            Processes.Join(group.Name, args.Count == 2 ? TargetOf((PidValue)args[1]) : Self("group-join"));
            return Boolean(true);
        });

        DefineBuiltin("group-leave", args =>
        {
            if (args is not [KeywordValue group, ..] || args.Count > 2 || args.Count == 2 && args[1] is not PidValue)
                throw new EvalException("group-leave expects (group-leave :group [pid])", default);
            Processes.Leave(group.Name, args.Count == 2 ? TargetOf((PidValue)args[1]) : Self("group-leave"));
            return Boolean(true);
        });

        DefineBuiltin("group-members", args =>
            args is [KeywordValue group]
                ? new List([.. Processes.Members(group.Name).Select(m => (SExprBase)m.Pid)])
                : throw new EvalException("group-members expects (group-members :group)", default));

        DefineBuiltin("groups", args =>
            args.Count == 0
                ? new List([.. Processes.Groups().Select(g => (SExprBase)new KeywordValue(g))])
                : throw new EvalException("groups expects no arguments", default));

        DefineBuiltin("group-send", args =>
        {
            if (args is not [KeywordValue group, var message])
                throw new EvalException("group-send expects (group-send :group message)", default);
            var members = Processes.Members(group.Name);
            foreach (var member in members) member.Mailbox.Post(MessageCopy.Of(message));
            return new IntValue(members.Length);
        });

        // What there is to know of the processes: (processes) are the pids alive, (process-info pid) is a task of a dict
        // of what is known of one, and (process-mailbox pid) is a task of the messages that are waiting in its mailbox.
        DefineBuiltin("processes", args =>
            args.Count == 0
                ? new List([.. Processes.Alive()])
                : throw new EvalException("processes expects no arguments", default));

        DefineBuiltin("process-info", args =>
            args is [PidValue pid]
                ? FromDotNet(Processes.Inspect(TargetOf(pid), messages: false))
                : throw new EvalException("process-info expects a pid", default));

        DefineBuiltin("process-mailbox", args =>
            args is [PidValue pid]
                ? FromDotNet(Processes.Inspect(TargetOf(pid), messages: true))
                : throw new EvalException("process-mailbox expects a pid", default));

        // The process that started the one running, or nil if the host did.
        DefineBuiltin("parent", args =>
            args.Count == 0
                ? Self("parent").Parent ?? (SExprBase)NilValue.Instance
                : throw new EvalException("parent expects no arguments", default));

        DefineBuiltin("ref?", args => Boolean(args is [RefValue]));

        DefineBuiltin("receive-timeout?", args => Boolean(args is [ReceiveTimeout]));
    }
}

/// <summary>What spawn does about a mutable argument, or a variable its function uses.</summary>
public enum SharingCheck
{
    /// <summary>Nothing is said.</summary>
    Off,

    /// <summary>It is told to <see cref="Evaluator.SharingWarning"/>, and the process starts.</summary>
    Warn,

    /// <summary>It is an error, and the process does not start.</summary>
    Strict
}
