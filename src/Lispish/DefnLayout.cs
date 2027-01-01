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

    // Where the body starts, past the parameters, a ":returns T" and a doc that follows them.
    public static int BodyAt(List form)
    {
        var at = AfterReturns(form, ParametersAt(form) + 1);
        return form.Count > at + 1 && form[at] is StringValue ? at + 1 : at;
    }

    // Before the parameters, or else the first of more than one body form.
    public static string? Doc(List form)
    {
        var at = ParametersAt(form);
        if (form.Count > 3 && form[2] is StringValue first) return first.Value;
        var body = AfterReturns(form, at + 1);
        return form.Count > body + 1 && form[body] is StringValue after ? after.Value : null;
    }

    // Where a body that starts at this place goes on, past a ":returns T" if it has one.
    public static int AfterReturns(List form, int at) =>
        form.Count > at + 1 && form[at] is KeywordValue { Name: "returns" } ? at + 2 : at;
}
