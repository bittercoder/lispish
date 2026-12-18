namespace Lispish;

// Processes: (spawn function argument...) starts one and gives its pid, (send pid message) puts a message in its mailbox,
// (self) is the pid of the process running, and receive, which core.lsp makes, waits for a message that one of its clauses
// matches. They all run on one thread, so they never run at the same time, and take turns where they wait.
public sealed partial class Evaluator
{
    // The longest that a timer waits, in milliseconds, which is a little under 50 days.
    private const long MaxWait = 4_294_967_294;

    private ProcessSystem? _processes;

    private ProcessSystem Processes => LazyInitializer.EnsureInitialized(ref _processes, () => new ProcessSystem(this))!;

    /// <summary>
    /// What is told of a process that ended with an error, which is also its reason for ending. It is written to
    /// standard error unless this is set. It is called on the thread that runs the processes.
    /// </summary>
    public Action<PidValue, Exception> ProcessCrashed { get; set; } = (pid, error) =>
        Console.Error.WriteLine($"Process {pid.ToSyntax()} crashed:\n{DiagnosticRenderer.Render(error, DiagnosticRenderer.ColorsStandardError)}");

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

    private void DefineProcesses()
    {
        DefineBuiltin("spawn", args =>
        {
            if (args.Count == 0 || args[0] is not (BuiltinFunction or ClosureValue or GenericFunction))
                throw new EvalException("spawn expects (spawn function argument...)", default);
            return Processes.Spawn(args[0], [.. args.Skip(1)]);
        });

        DefineBuiltin("self", args =>
            args.Count == 0
                ? ProcessSystem.Current?.Pid ?? throw new EvalException("self: not in a process", default)
                : throw new EvalException("self expects no arguments", default));

        DefineBuiltin("send", args =>
        {
            if (args is not [PidValue pid, var message])
                throw new EvalException("send expects (send pid message)", default);
            pid.Target?.Mailbox.Post(MessageCopy.Of(message));
            return message;
        });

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
            long? milliseconds = timeout is IntValue n
                ? n.Value < 0 ? throw new EvalException("receive: after expects a number of milliseconds that is not negative", default)
                : n.Value > MaxWait ? throw new EvalException("receive: after is too long to wait, as a timer counts up to 49 days", default)
                : n.Value
                : null;
            return FromDotNet(process.Mailbox.Receive(accept, milliseconds));
        });

        DefineBuiltin("receive-timeout?", args => Boolean(args is [ReceiveTimeout]));
    }
}
