namespace Lispish.Playground;

/// <summary>What happened at a step of a recorded run.</summary>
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

/// <summary>A variable, watch or result as written. <see cref="Failed"/> means the value is why there is none.</summary>
public sealed record RecordedValue(string Name, string Value, bool Failed = false);

/// <summary>A node of a flow: its id, the function that describes it and the nodes it reads.</summary>
public sealed record RecordedNode(string Id, string Kind, IReadOnlyList<string> Inputs);

/// <summary>A moment of a run.</summary>
/// <param name="Stack">
/// The calls that are waiting or running, each with the values it was given, innermost first. A very deep stack is cut
/// short.
/// </param>
/// <param name="Depth">How many calls there were, including any cut from <paramref name="Stack"/>.</param>
/// <param name="Variables">
/// The names of the innermost call, or at the top level what the program has defined so far.
/// </param>
/// <param name="OutputCount">How much of <see cref="Recording.Output"/> had been shown.</param>
public sealed record RecordedStep(
    StepKind Kind, int Line, IReadOnlyList<string> Stack, int Depth, IReadOnlyList<RecordedValue> Variables,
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
/// <param name="Failed">Whether an error stopped the program.</param>
public sealed record Recording(
    IReadOnlyList<RecordedStep> Steps, IReadOnlyList<PlaygroundOutput> Output, IReadOnlyList<RecordedNode> Flow,
    bool Truncated, bool Failed);
