namespace Lispish;

// (:meta entry...), as it is written in a definition. It is taken out before the rest of the definition is read.
internal static class MetaClause
{
    public static bool Is(SExprBase? form) => form is List { IsEmpty: false, First: KeywordValue { Name: "meta" } };

    /// <summary>
    /// Whether this can only be meant as a clause, wherever it is written: <c>(:meta m)</c> reads a key of a map.
    /// </summary>
    public static bool IsClause(SExprBase? form) => Is(form) && ((List)form!).Rest.ToArray().All(e => e is List);

    /// <summary>The list without the (:meta ...) at <paramref name="at"/>, and that clause.</summary>
    public static (List Left, List? Clause) Take(List list, int at)
    {
        if (list.Count <= at || !Is(list[at])) return (list, null);
        var items = list.ToArray();
        return (BindingList.Build([.. items[..at], .. items[(at + 1)..]], list.Position), (List)items[at]);
    }

    /// <summary>A (def name value) without the clause after its name. <c>(def v (:meta m))</c> has a value there.</summary>
    public static (List Left, List? Clause) TakeDef(List form) => form.Count > 3 ? Take(form, 2) : (form, null);

    /// <summary>A parameter or field without its (:meta ...), which is written last; a name alone if only it is left.</summary>
    public static (SExprBase Bare, List? Clause) Strip(SExprBase written)
    {
        if (written is not List { Count: >= 2 } list || !IsClause(list[list.Count - 1])) return (written, null);
        var items = list.ToArray();
        var clause = (List)items[^1];
        return items.Length == 2 ? (items[0], clause) : (BindingList.Build(items[..^1], list.Position), clause);
    }
}
