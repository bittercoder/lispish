namespace Lispish;

// (defn name [doc] [parameter...] body...), where a string is the doc only if something follows it.
internal static class DefnLayout
{
    public static int ParametersAt(List form)
    {
        var at = form.Count > 3 && form[2] is StringValue ? 3 : 2;
        // (:meta ...) follows the doc.
        return form.Count > at + 1 && MetaClause.Is(form[at]) ? at + 1 : at;
    }

    // Before the parameters, or else the first of more than one body form.
    public static string? Doc(List form)
    {
        var at = ParametersAt(form);
        if (form.Count > 3 && form[2] is StringValue first) return first.Value;
        return form.Count > at + 2 && form[at + 1] is StringValue after ? after.Value : null;
    }
}
