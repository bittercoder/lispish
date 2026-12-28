namespace Lispish.Playground;

public enum StepKind
{
    /// <summary>A line has been reached.</summary>
    Line,

    /// <summary>A function has returned.</summary>
    Return,

    /// <summary>An item has entered a node of a flow.</summary>
    Node,

    /// <summary>The run is over.</summary>
    End
}

/// <summary>
/// A call that is waiting, or running: the function's name, the call with the values it was given, and the line it has
/// reached.
/// </summary>
public sealed record RecordedFrame(string Name, string Call, int Line);

/// <summary>A variable, watch or result as written. <see cref="Failed"/> means the value is why there is none.</summary>
public sealed record RecordedValue(string Name, string Value, bool Failed = false);

/// <summary>A node of a flow: its id, the function that describes it and the nodes it reads.</summary>
public sealed record RecordedNode(string Id, string Kind, IReadOnlyList<string> Inputs);

/// <summary>A moment of a run.</summary>
/// <param name="Stack">The calls, innermost first.</param>
/// <param name="Variables">
/// The names of the innermost call, or at the top level what the program has defined so far.
/// </param>
/// <param name="OutputCount">How much of <see cref="Recording.Output"/> had been shown.</param>
public sealed record RecordedStep(
    StepKind Kind, int Line, IReadOnlyList<RecordedFrame> Stack, IReadOnlyList<RecordedValue> Variables,
    IReadOnlyList<RecordedValue> Watches, int OutputCount)
{
    public RecordedValue? Returned { get; init; }

    public string? Node { get; init; }

    public string? Item { get; init; }

    /// <summary>For a recursion, the whole calculation as far as it has got, such as <c>(* 5 (factorial 4))</c>.</summary>
    public string? Unfolded { get; init; }
}

/// <summary>A whole run, step by step.</summary>
/// <param name="Flow">The nodes of the first flow that ran, or none if no flow did.</param>
/// <param name="Truncated">Whether the run had more steps than were recorded.</param>
public sealed record Recording(
    IReadOnlyList<RecordedStep> Steps, IReadOnlyList<PlaygroundOutput> Output, IReadOnlyList<RecordedNode> Flow,
    bool Truncated);
