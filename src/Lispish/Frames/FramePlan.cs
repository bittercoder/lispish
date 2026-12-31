using System.Collections.Immutable;

namespace Lispish;

/// <summary>
/// Where the program wrote a step of a lazy plan: the call, where there is one to be had, and its place. An error that
/// the step raises when the plan is run is put there.
/// </summary>
internal readonly record struct FrameSite(List? Call, SourcePosition At);

/// <summary>A verb of lispish.frames, which works the same on a frame and as a step of a plan.</summary>
internal sealed record FrameVerb(string Name, Func<IReadOnlyList<SExprBase>, SExprBase> Run)
{
    /// <summary>The name without f/.</summary>
    public string Short { get; } = Name[2..];
}

/// <summary>
/// A node of a lazy plan, which says what is to be done and does none of it. <see cref="Schema"/> is a frame of no rows
/// with the columns that the node gives, as far as they can be told before the plan is run, or null where they cannot.
/// A column of it is of any type where its type cannot be told.
/// </summary>
internal abstract record FramePlan
{
    public FrameSite Site { get; init; }

    public FrameValue? Schema { get; init; }

    /// <summary>
    /// The columns that are read from text, whose type is not known until they are, but is one type, so that they can be
    /// put in order.
    /// </summary>
    public ImmutableHashSet<string> FromText { get; init; } = ImmutableHashSet<string>.Empty;
}

/// <summary>A frame that the program already has.</summary>
internal sealed record FrameSource(FrameValue Frame) : FramePlan;

/// <summary>A file to read: as the program wrote its path, and in full.</summary>
internal sealed record ScanSource(string Path, string FullPath, SExprBase Options) : FramePlan;

/// <summary>
/// A file that something else reads, such as DuckDB a Parquet file. <see cref="Read"/> gives its rows in batches of about
/// a number of rows, with at least the columns wanted, all where null, and at least one batch.
/// </summary>
internal sealed record ReaderSource(
    string Format, string Path, Func<IReadOnlySet<string>?, int, IEnumerable<FrameValue>> Read) : FramePlan;

/// <summary>
/// A verb to apply to what the inputs give. The arguments are those of the verb, in which each frame's place is taken by
/// the input when it is run.
/// </summary>
internal sealed record FrameStep : FramePlan
{
    public required FrameVerb Verb { get; init; }
    public required ImmutableArray<SExprBase> Arguments { get; init; }
    public required ImmutableArray<FramePlan> Inputs { get; init; }

    /// <summary>For a group-by, groups of no rows with its keys, which is what an agg of it is checked against.</summary>
    public GroupedFrameValue? Groups { get; init; }

    /// <summary>The steps that a filter was moved past, to run sooner than it was written, the nearest first.</summary>
    public ImmutableArray<string> MovedPast { get; init; } = [];

    /// <summary>
    /// For a join that filters were moved into, the join as it was written, which is run instead where the data is such
    /// that the order matters.
    /// </summary>
    public FrameStep? AsWritten { get; init; }

    public bool Is(string verb) => Verb.Short == verb;
}

/// <summary>A lazy plan, as a program holds it.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record LazyFrameValue(FramePlan Plan) : SExprBase
{
    internal override string KindName => "LazyFrame";

    public override string ToSyntax()
    {
        var steps = new System.Collections.Generic.List<string>();
        var node = Plan;
        for (; node is FrameStep step; node = step.Inputs[0]) steps.Add(step.Verb.Short);
        steps.Add(node switch
        {
            ScanSource => "scan",
            ReaderSource reader => "scan-" + reader.Format,
            _ => "frame"
        });
        steps.Reverse();
        return $"#<plan {string.Join(' ', steps)}>";
    }
}
