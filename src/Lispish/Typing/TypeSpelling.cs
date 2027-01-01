namespace Lispish;

// How a type is written where that is not plain from what it means: the name that deftype gave it, what a computed type
// is written as, the cases of a match-arg that it is the union of, and which of them gave it, as "shape is :columns".
internal sealed record TypeSpelling(string? Alias = null, string? Rule = null, MatchArg? Match = null, string? Because = null)
{
    public static readonly TypeSpelling Plain = new();
}
