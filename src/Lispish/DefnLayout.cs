namespace Lispish;

// (defn name [doc] [parameter...] body...), where a string is the doc only if something follows it.
internal static class DefnLayout
{
    public static int ParametersAt(List form) => form.Count > 3 && form[2] is StringValue ? 3 : 2;

    // Before the parameters, or else the first of more than one body form.
    public static string? Doc(List form)
    {
        var at = ParametersAt(form);
        if (at == 3) return ((StringValue)form[2]).Value;
        return form.Count > at + 2 && form[at + 1] is StringValue after ? after.Value : null;
    }
}
