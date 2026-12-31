namespace Lispish;

public sealed partial class Evaluator
{
    private const string DeftypeUsage = "deftype expects (deftype Name \"doc\" type)";

    // The names that deftype has made, for completion.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _aliasedTypes = new();

    internal static (Symbol Name, string? Doc, SExprBase Type) ReadDeftype(List form)
    {
        var items = form.ToArray();
        var doc = items.Length == 4 ? items[2] as StringValue : null;
        if (items.Length != (doc is null ? 3 : 4) || items[1] is not Symbol name)
            throw new EvalException(DeftypeUsage, form.Position)
            {
                Explain = _ => new Diagnostic("Bad type declaration")
                {
                    Primary = new Label(default, "this is not a name and then a type"),
                    Hint = "Write a name and then the type, as in (deftype Port (Integer :min 1 :max 65535))."
                }
            };
        RequireIdentifier(GenericName.Bare(name.Name), name, "deftype");
        MatchArg.RequireResult(items[^1], isResult: false);
        return (name, doc?.Value, items[^1]);
    }

    // The names that the session has given types to, with the types, for completion.
    internal IEnumerable<(string Name, TypeExpr Type)> AliasedInSession() =>
        _aliasedTypes.Keys.Select(name => (name, Type: AliasInSession(name)))
            .Where(a => a.Type is not null).Select(a => (a.name, a.Type!));

    internal TypeExpr? AliasInSession(string name) =>
        (_replScope ?? _global).TryLookup(name, out var value) && value is TypeAliasValue alias ? alias.Type : null;

    // A type or record that the session has declared, by its name.
    internal TypeExpr? TypeInSession(string name) => AliasInSession(name)?.Named(name)
        ?? (_recordTypes.TryGetValue(name, out var record) ? Declaring(new DeclaredType(name, record, null), record.Use) : null);

    internal Symbol EvalDeftype(List form, Environment env)
    {
        var (full, doc, written) = ReadDeftype(form);
        var (name, variables) = (GenericName.Bare(full), GenericName.Split(full.Name).Variables);
        RequireBindable(name, env);
        var read = TypeSyntax.Read(written, symbol => variables.Contains(symbol.Name)
            ? new TypeVariable(symbol.Name)
            : TypeNamedBy(symbol, env), keyword => ConstraintNamedBy(keyword, env));
        var type = variables.Count == 0 ? read.Named(name.Name) : new GenericType(name.Name, variables, read);
        env.Define(name.Name, new TypeAliasValue(name.Name, type, doc) { DefinedAt = name.Position });
        _aliasedTypes[name.Name] = true;
        return name;
    }
}
