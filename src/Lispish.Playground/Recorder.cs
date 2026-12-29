using System.Text.Json.Serialization;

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
public sealed record RecordedValue(string Name, string Value, bool Failed = false)
{
    /// <summary>
    /// The value taken apart, as a place in <see cref="Recording.Trees"/>, or null if it failed or the recording had no
    /// room for it.
    /// </summary>
    public int? Tree { get; init; }
}

/// <summary>A value taken apart, so that what is in it can be looked at.</summary>
/// <param name="Kind">
/// One of list, vector, map, set, record and object, or value for one that has no inside or is not opened.
/// </param>
/// <param name="Text">The value as written, cut short if it is long.</param>
/// <param name="Parts">What is in it, or null for a value that has no inside. A long collection has only its first.</param>
/// <param name="Count">How many things are in it, or -1 if that is not known, as for a lazy sequence.</param>
/// <param name="Name">The type of a record or an object.</param>
public sealed record RecordedTree(string Kind, string Text, IReadOnlyList<RecordedPart>? Parts, int Count, string? Name)
{
    /// <summary>
    /// Whether it is a list that is written in shorthand, such as <c>'x</c> or <c>#(inc %)</c>, so that its text is not
    /// its parts in brackets.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Shorthand { get; init; }
}

/// <summary>Something in a value.</summary>
/// <param name="Key">The key, field or position that it is at.</param>
/// <param name="Tree">Its place in <see cref="Recording.Trees"/>.</param>
/// <param name="Before">
/// With <paramref name="After"/>, what to write around an expression for the whole value to get this part, or null if
/// it cannot be got at.
/// </param>
/// <param name="After">What to write after that expression.</param>
public sealed record RecordedPart(string Key, int Tree, string? Before, string? After);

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
    bool Truncated, bool Failed)
{
    /// <summary>The values of the variables and watches taken apart. One that stays the same is here once.</summary>
    public IReadOnlyList<RecordedTree> Trees { get; init; } = [];
}
