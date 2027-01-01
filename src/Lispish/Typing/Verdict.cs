namespace Lispish;

/// <summary>How the values of one type stand to another, by what the run admits of the other.</summary>
internal enum Answer
{
    /// <summary>None of them is admitted.</summary>
    No,

    /// <summary>Some may be and some may not, or it cannot be told before running.</summary>
    Maybe,

    /// <summary>Every one is admitted.</summary>
    Yes
}

internal enum ReasonKind
{
    Mismatch,

    /// <summary>The two share only the collections or instances that hold none of what differs, such as the empty list.</summary>
    ItemsNeverFit,

    MissingKey,
    MayBeNil,
    SomeChoicesDoNot,

    /// <summary>A number, of which only some are of the type wanted.</summary>
    NarrowerNumber,

    /// <summary>Some values are admitted, and which is not something the types say.</summary>
    NotAll,

    /// <summary>A type of which nothing is known.</summary>
    Unknown,

    OnlyRunningCanTell
}

/// <summary>Why an answer is not yes: what differs, where in the two types, and the reason below it.</summary>
internal sealed record Reason(ReasonKind Kind, TypeExpr Given, TypeExpr Wanted, Reason? Because = null)
{
    public IReadOnlyList<PathStep> Path { get; init; } = [];
}

internal readonly record struct Verdict(Answer Answer, Reason? Why = null)
{
    public static readonly Verdict Yes = new(Answer.Yes);

    // No value of the one is of the other, or only one that holds nothing of what differs, such as the empty list.
    public bool IsRefusal => Answer == Answer.No || Why?.Kind == ReasonKind.ItemsNeverFit;
}
