namespace Lispish;

// The types that a text declares with deftype, which may not have run.
internal static class TextTypes
{
    public static IEnumerable<(string Name, TypeExpr Type)> Aliases(string text)
    {
        foreach (var node in Syntax.Of(text).Top)
        {
            if (node.Head is not { } head || text[head.Start..head.End] != "deftype"
                || HalfWritten.Forms(text, node.Start, node.End) is not [List form])
                continue;
            if (Read(form) is { } alias) yield return alias;
        }
    }

    public static TypeExpr? Alias(string text, string name) => Aliases(text).FirstOrDefault(a => a.Name == name).Type;

    private static (string, TypeExpr)? Read(List form)
    {
        try
        {
            var (name, _, type) = Evaluator.ReadDeftype(form);
            return (GenericName.Bare(name.Name), TypeSyntax.Read(type));
        }
        catch (EvalException)
        {
            return null;
        }
    }
}
