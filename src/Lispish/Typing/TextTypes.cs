using System.Runtime.CompilerServices;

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

    private sealed record Declarations(List<(string Name, TypeExpr Type)> Aliases, Dictionary<string, TypeExpr> Known);

    // An editor asks of the same text for each type it reads, so what a text declares is kept for as long as it is.
    private static readonly ConditionalWeakTable<string, Declarations> Types = [];

    private static readonly ConditionalWeakTable<string, List<(string Name, Constraint Constraint)>> Rules = [];

    private static Declarations Declared(string text) => Types.GetValue(text, ReadTypes);

    // In the order written, as each may be worked out from those before it.
    private static Declarations ReadTypes(string text)
    {
        var aliases = new List<(string, TypeExpr)>();
        var known = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
        TypeExpr Named(Symbol symbol) =>
            known.GetValueOrDefault(symbol.Name) ?? new NamedType(TypeSyntax.Canonical(symbol.Name));
        foreach (var written in Declaring(text, "deftype", "defrecord"))
            if (Record(written) is not { } form) continue;
            else if (((Symbol)form.First).Name == "defrecord")
            {
                if (form.Count > 2 && form[1] is Symbol record)
                    known[record.Name] = new RecordStaticType(record.Name,
                        new Lazy<IReadOnlyList<RecordStaticType.Field>>(Fields(form, Named)));
            }
            else if (Read(form, Named) is var (name, type))
            {
                aliases.Add((name, type));
                known[name] = type is GenericType ? type : type.Named(name);
            }

        return new(aliases, known);
    }

    // A distinct type is the record that it makes. Null where it is written wrongly.
    private static List? Record(List form)
    {
        try
        {
            return DistinctTypes.Is(form) ? DistinctTypes.AsRecord(form) : form;
        }
        catch (EvalException)
        {
            return null;
        }
    }

    /// <summary>
    /// The fields of a record as a defrecord writes them; a type that cannot be read is Any. Without
    /// <paramref name="placed"/>, where each type is written is left out.
    /// </summary>
    public static List<RecordStaticType.Field> Fields(List form, Func<Symbol, TypeExpr> named, bool placed = false)
    {
        form = Evaluator.WithoutRecordDoc(form).Left;
        while (MetaClause.Take(form, 2) is (var left, { })) form = left;
        var at = form.Count > 2 && form[2] is KeywordValue { Name: "struct" } ? 3 : 2;
        return FieldsIn(form.Count > at ? BindingList.Items(form[at]) ?? [] : [], named, placed);
    }

    /// <summary>As <see cref="Fields"/>, of the fields as they are written, such as those of a union's case.</summary>
    public static List<RecordStaticType.Field> FieldsIn(
        IEnumerable<SExprBase> fields, Func<Symbol, TypeExpr> named, bool placed)
    {
        var read = new List<RecordStaticType.Field>();
        foreach (var written in fields)
        {
            var bare = MetaClause.Strip(written).Bare;
            var (field, type) = TypeSyntax.IsAnnotated(bare) ? TypeSyntax.Split((List)bare) : (bare, null);
            if (field is not Symbol name) continue;
            var meant = TypeExpr.Any;
            try
            {
                if (type is not null) meant = TypeSyntax.Read(type, named);
            }
            catch (EvalException)
            {
                // The form's own check says what is wrong with it.
            }

            // A place in another file cannot be shown beside this one.
            read.Add(new(name.Name, meant, placed ? type?.Position ?? default : default));
        }

        return read;
    }

    public static IEnumerable<(string Name, Constraint Constraint)> Constraints(string text) =>
        Rules.GetValue(text, ReadConstraints);

    private static List<(string Name, Constraint Constraint)> ReadConstraints(string text)
    {
        var rules = new List<(string, Constraint)>();
        var aliases = new Dictionary<string, TypeExpr>(StringComparer.Ordinal);
        foreach (var (name, type) in Aliases(text)) aliases[name] = type;
        foreach (var form in Declaring(text, "defconstraint"))
            if (Constraint(form, aliases) is { } found) rules.Add((found.Name, found));
        return rules;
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

    private static IEnumerable<List> Declaring(string text, params string[] words)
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
            var (full, _, type, _) = Evaluator.ReadDeftype(form);
            var (name, variables) = GenericName.Split(full.Name);
            var read = TypeSyntax.Read(type, symbol => variables.Contains(symbol.Name)
                ? new TypeVariable(symbol.Name)
                : named(symbol));
            return (name, variables.Count == 0 ? read : new GenericType(name, variables, read));
        }
        catch (EvalException)
        {
            return null;
        }
    }
}
