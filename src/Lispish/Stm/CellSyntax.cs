namespace Lispish;

// How an atom or a tref is written, each of which can hold itself, maybe by way of others.
internal static class CellSyntax
{
    [ThreadStatic] private static HashSet<SExprBase>? _writing;

    public static string Write(SExprBase cell, string kind, SExprBase value)
    {
        var writing = _writing ??= new(ReferenceEqualityComparer.Instance);
        if (!writing.Add(cell)) return $"#<{kind} ...>";
        try
        {
            return $"#<{kind} {value.ToSyntax()}>";
        }
        finally
        {
            writing.Remove(cell);
        }
    }
}
