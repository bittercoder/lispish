namespace Lispish;

// A &key parameter may be written (name default "description").
internal static class OptionNotes
{
    public static bool IsDescribed(SExprBase parameter) => parameter is List { Count: 3 } list && list[2] is StringValue;

    // The doc with a line for each described option, so that all that shows a doc shows them.
    public static string? AddTo(string? doc, IEnumerable<SExprBase> parameters)
    {
        var notes = AfterKey(parameters)
            .Where(IsDescribed)
            .Cast<List>()
            .Select(option => $":{option[0].ToSyntax()} - {((StringValue)option[2]).Value}");
        var all = string.Join("\n\n", doc is null ? notes : notes.Prepend(doc));
        return all.Length == 0 ? null : all;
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

    private static IEnumerable<SExprBase> AfterKey(IEnumerable<SExprBase> parameters) =>
        parameters.SkipWhile(p => p is not Symbol { Name: "&key" }).Skip(1);
}
