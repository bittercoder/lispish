namespace Lispish;

// The types and constraints that a text declares, which may not have run.
internal static class TextTypes
{
    public static IEnumerable<(string Name, TypeExpr Type)> Aliases(string text) => Declared(text).Aliases;

    /// <summary>
    /// What a name means as a type in a text that may not have run: a deftype or a record that it declares, or else one
    /// that the session has. Any other name is kept as written.
    /// </summary>
    public static Func<Symbol, TypeExpr> Named(string text, Evaluator? session = null)
    {
        var (_, known) = Declared(text);
        return symbol => known.GetValueOrDefault(symbol.Name) ?? session?.TypeInSession(symbol.Name)
            ?? new NamedType(TypeSyntax.Canonical(symbol.Name));
    }

    // In the order written, as each may be worked out from those before it.
    private static (List<(string Name, TypeExpr Type)> Aliases, Dictionary<string, TypeExpr> Known) Declared(string text)
    {
        var aliases = new List<(string, TypeExpr)>();
        var known = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
        TypeExpr Named(Symbol symbol) =>
            known.GetValueOrDefault(symbol.Name) ?? new NamedType(TypeSyntax.Canonical(symbol.Name));
        foreach (var form in Declarations(text, "deftype", "defrecord"))
            if (((Symbol)form.First).Name == "defrecord")
            {
                if (form.Count > 2 && form[1] is Symbol record)
                    known[record.Name] = new NamedType(record.Name) { Fields = Fields(form, Named) };
            }
            else if (Read(form, Named) is var (name, type))
            {
                aliases.Add((name, type));
                known[name] = type.Named(name);
            }

        return (aliases, known);
    }

    /// <summary>The fields of a record as a defrecord writes them; a type that cannot be read is Any.</summary>
    public static ShapeType Fields(List form, Func<Symbol, TypeExpr> named)
    {
        while (MetaClause.Take(form, 2) is (var left, { })) form = left;
        var at = form.Count > 2 && form[2] is KeywordValue { Name: "struct" } ? 3 : 2;
        var fields = form.Count > at ? BindingList.Items(form[at]) : null;
        return new ShapeType([.. (fields ?? []).Select(written => Field(MetaClause.Strip(written).Bare, named)).OfType<ShapeEntry>()]);
    }

    private static ShapeEntry? Field(SExprBase written, Func<Symbol, TypeExpr> named)
    {
        try
        {
            var (field, type) = written is List list && TypeSyntax.IsAnnotated(list) ? TypeSyntax.Split(list) : (written, null);
            return field is Symbol name ? new ShapeEntry(name.Name, type is null ? TypeExpr.Any : TypeSyntax.Read(type, named)) : null;
        }
        catch (EvalException)
        {
            return written is List { First: Symbol name } ? new ShapeEntry(name.Name, TypeExpr.Any) : null;
        }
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
            return Evaluator.Declared(Evaluator.ReadDefconstraint(form), type => TypeSyntax.Read(type, Named));
        }
        catch (EvalException)
        {
            return null;
        }
    }

    private static IEnumerable<List> Declarations(string text, params string[] words)
    {
        foreach (var node in Syntax.Of(text).Top)
            if (node.Head is { } head && words.Contains(text[head.Start..head.End])
                && HalfWritten.Forms(text, node.Start, node.End) is [List form])
                yield return form;
    }

    public static TypeExpr? Alias(string text, string name) => Aliases(text).FirstOrDefault(a => a.Name == name).Type;

    private static (string, TypeExpr)? Read(List form, Func<Symbol, TypeExpr> named)
    {
        try
        {
            var (name, _, type) = Evaluator.ReadDeftype(form);
            return (name.Name, TypeSyntax.Read(type, named));
        }
        catch (EvalException)
        {
            return null;
        }
    }
}
