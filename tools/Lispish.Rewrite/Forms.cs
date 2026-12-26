namespace Lispish.Rewrite;

/// <summary>What is written at a position of a form.</summary>
internal enum Slot
{
    Parameters,
}

internal sealed record FormRule(string? NewName = null, int? At = null, Slot Slot = Slot.Parameters);

internal static class Forms
{
    /// <summary>Where each form binds names. Forms that are not here are code all through.</summary>
    public static readonly IReadOnlyDictionary<string, FormRule> Table = new Dictionary<string, FormRule>
    {
        ["lambda"] = new("fn", 1),
        ["async-lambda"] = new("fn-async", 1),
        ["fn"] = new(At: 1),
        ["fn-async"] = new(At: 1),
    };
}
