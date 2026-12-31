namespace Lispish;

// The types and constraints that a text declares, which may not have run.
internal static class TextTypes
{
    public static IEnumerable<(string Name, TypeExpr Type)> Aliases(string text)
    {
        foreach (var form in Declarations(text, "deftype"))
            if (Read(form) is { } alias) yield return alias;
    }

    public static IEnumerable<(string Name, Constraint Constraint)> Constraints(string text)
    {
        var aliases = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
        foreach (var (name, type) in Aliases(text)) aliases[name] = type;
        foreach (var form in Declarations(text, "defconstraint"))
            if (Constraint(form, aliases) is { } found) yield return (found.Name, found);
    }

    /// <summary>A constraint as its <c>defconstraint</c> writes it, without what runs it; null if it is half written.</summary>
    public static Constraint? Constraint(List form, IReadOnlyDictionary<string, TypeExpr>? aliases = null)
    {
        TypeExpr Named(Symbol symbol) => aliases?.GetValueOrDefault(symbol.Name)
            ?? new NamedType(TypeSyntax.Canonical(symbol.Name));
        try
        {
            var source = Evaluator.ReadDefconstraint(form);
            return Evaluator.Declared(source, type => TypeSyntax.Read(type, Named)) with
            {
                Source = (source.Check, source.Error)
            };
        }
        catch (EvalException)
        {
            return null;
        }
    }

    private static IEnumerable<List> Declarations(string text, string word)
    {
        foreach (var node in Syntax.Of(text).Top)
            if (node.Head is { } head && text[head.Start..head.End] == word
                && HalfWritten.Forms(text, node.Start, node.End) is [List form])
                yield return form;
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
