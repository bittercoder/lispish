namespace Lispish;

// (deftype Name :distinct T) makes what (defrecord Name :struct [(value :type T)]) makes, so what reads or runs the one
// reads it as the other.
internal static class DistinctTypes
{
    public static bool Is(List form) =>
        form is { Count: >= 3, First: Symbol head } && Evaluator.Unprefixed(head.Name) == "deftype"
        && form.Skip(2).Any(part => part is KeywordValue { Name: "distinct" });

    public static bool Is(string text, Node form) =>
        form.Head is { } head && Evaluator.Unprefixed(text[head.Start..head.End]) == "deftype"
        && form.Children.Any(c => text[c.Start..c.End] == ":distinct");

    // How a distinct type is made, where the form is one.
    public static CallSignature? Signature(string text, Node form, string name) =>
        Is(text, form) && form.Children is [_, var named, ..] && text[named.Start..named.End] == name
            ? CallSignature.Of(name, ["value"])
            : null;

    // The record that a distinct type makes, any other form as it is, and null where a distinct one is written wrongly.
    public static List? TryAsRecord(List form)
    {
        if (!Is(form)) return form;
        try
        {
            return AsRecord(form);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    public static List AsRecord(List form)
    {
        var (name, doc, type, _) = Evaluator.ReadDeftype(form);
        var field = new List([new Symbol("value") { Position = type.Position }, new KeywordValue("type"), type])
            { Position = type.Position };
        SExprBase[] said = doc is null ? [] : [new StringValue(doc)];
        return new List([new Symbol("defrecord"), name, .. said, new KeywordValue("struct"), VectorValue.Of(new List([field])) with { Position = type.Position }])
            { Position = form.Position };
    }
}
