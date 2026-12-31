namespace Lispish;

// A &key parameter may be written (name default "description").
internal static class OptionNotes
{
    public static bool IsDescribed(SExprBase parameter) => parameter is List { Count: 3 } list && list[2] is StringValue;

    // The doc with a line for each option that is described, and for each parameter with a set of values, so that all
    // that shows a doc shows them. The parameters are those without their types, which are in step with them.
    public static string? AddTo(string? doc, (IEnumerable<SExprBase> Parameters, SExprBase?[]? Types) split)
    {
        var keys = false;
        var notes = new System.Collections.Generic.List<string>();
        var i = 0;
        foreach (var parameter in split.Parameters)
        {
            var said = keys && IsDescribed(parameter) ? ((StringValue)((List)parameter)[2]).Value : null;
            var values = split.Types?[i] is { } type ? ValuesOf(type) : null;
            if (said is not null || values is not null)
            {
                var name = (parameter is List { IsEmpty: false } pair ? pair.First : parameter).ToSyntax();
                var note = values is null ? said! : said is null ? values : $"{said}. {values}";
                notes.Add($"{(keys ? ":" : "")}{name} - {note}");
            }

            keys |= parameter is Symbol { Name: "&key" };
            i++;
        }

        var all = string.Join("\n\n", doc is null ? notes : notes.Prepend(doc));
        return all.Length == 0 ? null : all;
    }

    // What the values of a set are, or null for a type that is not one. nil goes without saying.
    private static string? ValuesOf(SExprBase written)
    {
        if (written is not List { IsEmpty: false, First: Symbol head } list) return null;
        if (head.Name == "or") return list.Rest.Select(ValuesOf).FirstOrDefault(v => v is not null);
        if (head.Name is not ("one-of" or "suggest")) return null;

        var values = list.Rest.Where(v => v is not NilValue).Select(v =>
            v is List { Count: 2 } pair && pair[1] is StringValue said ? $"{pair[0].ToSyntax()} ({said.Value})" : v.ToSyntax());
        return $"{(head.Name == "one-of" ? "One of" : "Such as")} {string.Join(", ", values)}";
    }

    // The parameters as a signature writes them, without what describes them.
    public static IEnumerable<SExprBase> Without(IEnumerable<SExprBase> parameters)
    {
        var keys = false;
        foreach (var parameter in parameters)
        {
            if (!keys || !IsDescribed(parameter)) yield return parameter;
            else if (parameter is List option)
                yield return option[1].ToSyntax() == "nil" ? option[0] : BindingList.Build([option[0], option[1]], option.Position);
            keys |= parameter is Symbol { Name: "&key" };
        }
    }
}
