namespace Lispish;

internal static class SuggestedCode
{
    // A macro's parameters, or a group within them. Every list there takes an argument apart, so it is a vector.
    public static string Pattern(SExprBase pattern) => pattern is List list
        ? $"[{string.Join(' ', list.Select(Pattern))}]"
        : pattern.ToSyntax();
}
