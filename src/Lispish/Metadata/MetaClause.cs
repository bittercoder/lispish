namespace Lispish;

// (:meta entry...), as it is written in a definition. It is taken out before the rest of the definition is read.
internal static class MetaClause
{
    public static bool Is(SExprBase? form) => form is List { IsEmpty: false, First: KeywordValue { Name: "meta" } };

    /// <summary>The list without the first (:meta ...) at or after <paramref name="from"/>, and that clause.</summary>
    public static (List Left, List? Clause) Take(List list, int from)
    {
        var i = 0;
        for (var rest = list; !rest.IsEmpty; rest = rest.Rest, i++)
            if (i >= from && Is(rest.First))
            {
                var items = list.ToArray();
                return (BindingList.Build([.. items[..i], .. items[(i + 1)..]], list.Position), (List)rest.First);
            }

        return (list, null);
    }

    /// <summary>A parameter or field without its (:meta ...), which is written last; a name alone if only it is left.</summary>
    public static (SExprBase Bare, List? Clause) Strip(SExprBase written)
    {
        if (written is not List { Count: >= 2 } list || !Is(list[list.Count - 1])) return (written, null);
        var items = list.ToArray();
        var clause = (List)items[^1];
        return items.Length == 2 ? (items[0], clause) : (BindingList.Build(items[..^1], list.Position), clause);
    }
}
