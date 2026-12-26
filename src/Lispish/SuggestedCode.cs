namespace Lispish;

// Code that Lispish suggests, written with [ ] vectors. ToSyntax prints a vector as a value is printed, #(1 2).
internal static class SuggestedCode
{
    public static string Of(SExprBase code) => code switch
    {
        VectorValue vector => $"[{string.Join(' ', vector.Items.Select(Of))}]",
        List list when HasVector(list) => $"({string.Join(' ', list.Select(Of))})",
        _ => code.ToSyntax()
    };

    private static bool HasVector(List list) =>
        list.Any(item => item is VectorValue || item is List inner && HasVector(inner));
}
