namespace Lispish;

/// <summary>
/// A value that is changed by actions, which run one at a time on the thread pool, in the order they were sent. It can be
/// read and sent to from any process.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record AgentCell : AtomBase
{
    internal override string KindName => "Agent";

    private SExprBase _value;

    internal AgentCell(SExprBase value) => _value = value;

    /// <summary>The value after the last action that finished.</summary>
    public SExprBase Value
    {
        get => Volatile.Read(ref _value);
        internal set => Volatile.Write(ref _value, value);
    }

    internal Watching Watching { get; } = new();

    // Held while the queue, the error and whether it is running are read or changed.
    internal Lock Gate { get; } = new();
    internal Queue<AgentAction> Queue { get; } = new();
    internal bool Running { get; set; }

    /// <summary>What stopped it, until it is restarted. Actions still waiting are kept.</summary>
    internal Exception? Error { get; set; }

    internal SExprBase? ErrorHandler { get; set; }
    internal bool ContinuesAfterError { get; set; }

    public bool Equals(AgentCell? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    public override string ToSyntax() => Error is null ? "#<agent>" : "#<agent failed>";
}

// An action to run, or else a mark that says when those before it have run.
internal sealed record AgentAction(SExprBase? Function, SExprBase[] Arguments, SourcePosition At, TaskCompletionSource? Done)
{
    // What flows with the code that sent it, such as where its output goes.
    public ExecutionContext? Context { get; } = ExecutionContext.Capture();
}

public sealed partial class Evaluator
{
    private static readonly AsyncLocal<System.Collections.Generic.List<(AgentCell, AgentAction)>?> HeldSends = new();

    // Agents whose actions are queued or running, which a program that is ending waits for.
    private int _busyAgents;

    private void DefineAgents()
    {
        DefineBuiltin("agent", (args, at) =>
        {
            if (args.Count == 0) throw EvalException.Misused("agent takes a value, then options");
            var options = Options("agent", new List([.. args.Skip(1)]), 1, "validator", "error-handler", "error-mode", "meta");
            var agent = new AgentCell(args[0]);
            if (options.TryGetValue("validator", out var validator))
                SetValidator("agent", agent.Watching, agent.Value, validator.Value, at);
            if (options.TryGetValue("error-handler", out var handler))
                (agent.ErrorHandler, agent.ContinuesAfterError) = (Function(handler.Value, "agent", handler.Argument), true);
            if (options.TryGetValue("error-mode", out var mode)) agent.ContinuesAfterError = Continues("agent", mode.Value);
            return agent;
        },
            signature: ["value", "&key", "validator", "error-handler", (Parameter)"error-mode" with { Type = Choices.ErrorModes }, "meta"], doc: "Makes an agent, a value that is changed by actions sent to it, which run one at a time. Read it with deref or @. With no validator any value is accepted. An action that fails stops the agent, unless it has an :error-handler or :error-mode :continue.");
        DefineBuiltin("agent?", args => Boolean(One("agent?", args) is AgentCell),
            signature: ["x"], doc: "True if x is an agent.");
        DefineBuiltin("send-off", (args, at) => args.Count >= 2
                ? SendToAgent(AgentOf("send-off", args[0]), args, "send-off", at)
                : throw EvalException.Misused("send-off takes an agent, a function, and any arguments to it"),
            signature: ["agent", "f", "& args"], doc: "The same as send with an agent: puts (f value args...) in the agent, after the actions sent before.");
        DefineBuiltin("agent-error", args => AgentOf("agent-error", One("agent-error", args)).Error is { } error
                ? new DotNetObject(error)
                : NilValue.Instance,
            signature: ["agent"], doc: "The exception that stopped the agent, or nil if it is running.");
        DefineBuiltin("restart-agent", (args, at) =>
        {
            if (args.Count != 2) throw EvalException.Misused("restart-agent takes an agent and the value to go on from");
            var agent = AgentOf("restart-agent", args[0]);
            RefuseInTransaction("restart-agent", at);
            if (agent.Error is null)
                throw Wrong("restart-agent: the agent has not failed", at, "Nothing to restart",
                    "this agent is running", "Only an agent that has failed is restarted. Send it an action to change its value.");
            Validate("restart-agent", agent.Watching, args[1], at);
            agent.Value = args[1];
            bool start;
            lock (agent.Gate)
            {
                agent.Error = null;
                start = agent.Queue.Count > 0 && !agent.Running;
                if (start) agent.Running = true;
            }

            if (start) Start(agent);
            return args[1];
        },
            signature: ["agent", "value"], doc: "Lets a failed agent go on, from the value given. The actions that were waiting are then run.");
        DefineBuiltin("set-error-handler!", args =>
        {
            if (args.Count != 2) throw EvalException.Misused("set-error-handler! takes an agent and a function");
            AgentOf("set-error-handler!", args[0]).ErrorHandler = Function(args[1], "set-error-handler!", 1);
            return NilValue.Instance;
        },
            signature: ["agent", "f"], doc: "Calls (f agent exception) when an action of the agent fails.");
        DefineBuiltin("set-error-mode!", args =>
        {
            if (args.Count != 2) throw EvalException.Misused("set-error-mode! takes an agent and :fail or :continue");
            AgentOf("set-error-mode!", args[0]).ContinuesAfterError = Continues("set-error-mode!", args[1]);
            return NilValue.Instance;
        },
            signature: ["agent", (Parameter)"mode" with { Type = Choices.ErrorModes }], doc: "With :fail, an agent stops at an action that fails. With :continue, it goes on to the next.");
        DefineBuiltin("error-mode", args =>
                new KeywordValue(AgentOf("error-mode", One("error-mode", args)).ContinuesAfterError ? "continue" : "fail"),
            signature: ["agent"], doc: "The agent's error mode, :fail or :continue.");
        DefineBuiltin("await-for", (args, at) =>
        {
            if (args.Count < 2) throw EvalException.Misused("await-for takes a number of milliseconds, then agents");
            var milliseconds = WholeNumber(args[0], "await-for");
            var limit = TimeSpan.FromMilliseconds(Math.Clamp(milliseconds, 0, int.MaxValue));
            var done = AgentsDone("await-for", [.. args.Skip(1)], at);
            return Blocked("await-for", "an agent still has actions to run", async token =>
            {
                try
                {
                    await done.WaitAsync(limit, token);
                    return true;
                }
                catch (TimeoutException)
                {
                    return false;
                }
            }, "await");
        },
            signature: ["milliseconds", "agent", "& agents"], doc: "Waits, at most that long, for the actions sent to the agents so far, and says whether they all ran.");
        DefineBuiltin("%agents-done", (args, at) => new DotNetObject(AgentsDone("await", args, at)));
    }

    private static AgentCell AgentOf(string name, SExprBase value) => value as AgentCell
        ?? throw EvalException.Blaming($"{name}: expected an agent, got {value.ToSyntax()}",
            new Blame(0, name, "an agent", value));

    private static bool Continues(string name, SExprBase mode) => mode switch
    {
        KeywordValue { Name: "continue" } => true,
        KeywordValue { Name: "fail" } => false,
        _ => throw Wrong($"{name}: the error mode is {Choices.ErrorModes.Spelled()}, got {mode.ToSyntax()}", default,
            "Not an error mode", "this mode is unknown", $"Write {Choices.ErrorModes.Spelled()}.")
    };

    private SExprBase SendToAgent(AgentCell agent, IReadOnlyList<SExprBase> args, string name, SourcePosition at)
    {
        Function(args[1], name, 1);
        if (agent.Error is { } error) throw HasFailed(name, error, at);

        var action = new AgentAction(args[1], [.. args.Skip(2)], at, null);
        if (Transaction.Current is { } transaction) Hold(transaction);
        else Deliver(agent, action);
        return agent;

        // Its own scope, so that a send outside a transaction makes no closure.
        void Hold(Transaction into)
        {
            var (to, sent) = (agent, action);
            into.Sends.Add(() => Deliver(to, sent));
        }
    }

    // What an action sends is held until the action has changed its own agent.
    private void Deliver(AgentCell agent, AgentAction action)
    {
        if (HeldSends.Value is { } held) held.Add((agent, action));
        else Enqueue(agent, action);
    }

    private static EvalException HasFailed(string name, Exception error, SourcePosition at) =>
        new($"{name}: the agent has failed: {error.Message}", at, error)
        {
            Explain = _ => new Diagnostic("The agent has failed")
            {
                Primary = new Label(default, "an earlier action of this agent threw"),
                Text = error.Message,
                Hint = "Start it again with (restart-agent agent value), or make it with :error-mode :continue."
            }
        };

    private Task AgentsDone(string name, IReadOnlyList<SExprBase> agents, SourcePosition at)
    {
        if (HeldSends.Value is not null)
            throw Wrong($"{name}: an action cannot wait for agents", at, "An action that waits",
                "this would wait for the action it is in", "Wait outside the action, after sending it.");

        var marks = new System.Collections.Generic.List<Task>();
        foreach (var each in agents)
        {
            var agent = AgentOf(name, each);
            if (agent.Error is { } error) throw HasFailed(name, error, at);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Enqueue(agent, new AgentAction(null, [], at, done));
            marks.Add(done.Task);
        }

        return Task.WhenAll(marks);
    }

    private void Enqueue(AgentCell agent, AgentAction action)
    {
        bool start;
        lock (agent.Gate)
        {
            agent.Queue.Enqueue(action);
            start = !agent.Running && agent.Error is null;
            if (start) agent.Running = true;
        }

        if (start) Start(agent);
    }

    private void Start(AgentCell agent)
    {
        Interlocked.Increment(ref _busyAgents);
        ThreadPool.UnsafeQueueUserWorkItem(static run => run.Evaluator.Drain(run.Agent), (Evaluator: this, Agent: agent), false);
    }

    private void Drain(AgentCell agent)
    {
        var outer = Current;
        Current = this;
        try
        {
            while (!_disposed)
            {
                AgentAction action;
                lock (agent.Gate)
                {
                    if (agent.Error is not null || !agent.Queue.TryDequeue(out action!))
                    {
                        agent.Running = false;
                        return;
                    }
                }

                if (action.Done is { } done) done.TrySetResult();
                else if (action.Context is { } context)
                    ExecutionContext.Run(context, _ => Act(agent, action), null);
                else Act(agent, action);
            }
        }
        finally
        {
            Current = outer;
            Interlocked.Decrement(ref _busyAgents);
        }
    }

    private void Act(AgentCell agent, AgentAction action)
    {
        // The action is not part of the process that sent it.
        ProcessSystem.Leave();
        var sends = new System.Collections.Generic.List<(AgentCell, AgentAction)>();
        HeldSends.Value = sends;
        try
        {
            var old = agent.Value;
            var value = Invoke(action.Function!, [old, .. action.Arguments], action.At);
            if (TaskOf(value) is { } task)
            {
                task.GetAwaiter().GetResult();
                value = ResultOf(task);
            }

            Validate("send", agent.Watching, value, action.At);
            agent.Value = value;
            Notify(agent, agent.Watching, old, value, action.At);
            foreach (var (to, sent) in sends) Enqueue(to, sent);
        }
        catch (Exception error)
        {
            HeldSends.Value = null;
            Failed(agent, error, action.At);
        }
        finally
        {
            HeldSends.Value = null;
        }
    }

    // An action that fails is never silent: the handler is told, or else it is written out.
    private void Failed(AgentCell agent, Exception error, SourcePosition at)
    {
        if (!agent.ContinuesAfterError)
        {
            System.Collections.Generic.List<AgentAction> waiting;
            lock (agent.Gate)
            {
                agent.Error = error;
                waiting = [.. agent.Queue];
            }

            foreach (var mark in waiting)
                mark.Done?.TrySetException(HasFailed("await", error, mark.At));
        }

        try
        {
            if (agent.ErrorHandler is { } handler) Invoke(handler, [agent, new DotNetObject(error)], at);
            else UnseenFailed(Report(error));
        }
        catch (Exception inHandler)
        {
            UnseenFailed(Report(inHandler));
        }

        static string Report(Exception e) => "An action of an agent failed:\n" + (e is EvalException known
            ? DiagnosticRenderer.Render(known, DiagnosticRenderer.ColorsStandardError)
            : e.ToString());
    }
}
