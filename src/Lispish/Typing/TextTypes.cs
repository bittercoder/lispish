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
            if (DistinctTypes.TryAsRecord(written) is not { } form) continue;
            else if (((Symbol)form.First).Name == "defrecord")
            {
                if (form.Count > 2 && form[1] is Symbol record)
                    known[record.Name] = new WrittenRecord(record.Name,
                        new Lazy<IReadOnlyList<RecordField>>(Fields(form, Named)));
            }
            else if (Read(form, Named) is var (name, type))
            {
                aliases.Add((name, type));
                known[name] = type is GenericType ? type : type.Named(name);
            }

        return new(aliases, known);
    }

    /// <summary>
    /// The fields of a record as a defrecord writes them; a type that cannot be read is Any. Without
    /// <paramref name="placed"/>, where each type is written is left out.
    /// </summary>
    public static List<RecordField> Fields(List form, Func<Symbol, TypeExpr> named, bool placed = false)
    {
        return FieldsIn(Evaluator.WrittenFields(form), named, placed);
    }

    /// <summary>As <see cref="Fields"/>, of the fields as they are written, such as those of a union's case.</summary>
    public static List<RecordField> FieldsIn(
        IEnumerable<SExprBase> fields, Func<Symbol, TypeExpr> named, bool placed)
    {
        var read = new List<RecordField>();
        foreach (var written in fields)
        {
            var bare = MetaClause.Strip(written).Bare;
            var (field, type) = TypeSyntax.IsAnnotated(bare) ? TypeSyntax.Split((List)bare) : (bare, null);
            if (field is not Symbol name) continue;
            var meant = TypeExpr.Any;
            Admission? admission = null;
            try
            {
                if (type is not null) meant = TypeSyntax.Read(type, named);
                admission = Admission.Of(bare);
            }
            catch (EvalException)
            {
                // The form's own check says what is wrong with it.
            }

            // A place in another file cannot be shown beside this one.
            read.Add(new(name.Name, meant, placed ? type?.Position ?? default : default) { Admission = admission });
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

    // What the text's defconversion forms declare, by the names of the types.
    public static IEnumerable<UserConversion> Conversions(string text)
    {
        // Asked at each check and completion, of every required file, most of which declare none.
        if (!text.Contains("defconversion", StringComparison.Ordinal)) yield break;
        var forms = Declaring(text, "defconversion").ToList();
        if (forms.Count == 0) yield break;
        var own = OwnTypes(text);
        var module = ModuleNames.Declared([.. Declaring(text, "module")])?.Name ?? "";
        foreach (var form in forms)
        {
            Evaluator.ConversionSource source;
            try
            {
                source = Evaluator.ReadDefconversion(form);
            }
            catch (EvalException)
            {
                continue;
            }

            yield return new UserConversion(Bare(source.From), Bare(source.To), source.Explicit)
            {
                FromModule = own.Contains(source.From.Name) ? module : null,
                ToModule = own.Contains(source.To.Name) ? module : null
            };
        }

        static string Bare(Symbol name) => TypeSyntax.Canonical(Lispish.Conversions.Bare(name.Name));
    }

    // The records and unions that the text declares.
    public static IReadOnlySet<string> OwnTypes(string text)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var form in Declaring(text, "defrecord", "defunion"))
        {
            if (form.Skip(1).FirstOrDefault() is Symbol name) found.Add(name.Name);
            if (!Evaluator.Is(form.First, "defunion")) continue;
            foreach (var declared in form.Skip(2).OfType<List>())
                if (!declared.IsEmpty && declared.First is Symbol of) found.Add(of.Name);
        }

        return found;
    }

    // Names that may mean something other than the .NET type of that name: a deftype's, or one that is required.
    public static IReadOnlySet<string> NamesGiven(string text) =>
        Declaring(text, "deftype").Select(f => f.Skip(1).FirstOrDefault())
            .Concat(Declaring(text, "require").SelectMany(f => f.Skip(2).OfType<List>().SelectMany(l => l)))
            .OfType<Symbol>().Select(s => s.Name).ToHashSet(StringComparer.Ordinal);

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
