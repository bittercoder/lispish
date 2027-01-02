namespace Lispish;

public sealed partial class Evaluator
{
    private const string DeftypeUsage = "deftype expects (deftype Name \"doc\" type)";

    // The names that deftype has made, for completion.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _aliasedTypes = new();

    internal static (Symbol Name, string? Doc, SExprBase Type, bool Distinct) ReadDeftype(List form)
    {
        var items = form.ToList();
        var doc = items.Count > 3 ? items[2] as StringValue : null;
        var at = doc is null ? 2 : 3;
        var distinct = items.Count > at && items[at] is KeywordValue;
        if (distinct)
        {
            var written = (KeywordValue)items[at];
            if (written.Name != "distinct") throw UnknownDeftypeWord(written);
            if (items.Count == at + 1)
                throw BadDeftype("deftype: no type follows :distinct", written.Position, "no type follows this",
                    "Write the type that it holds after it, as in (deftype Meters :distinct Double).");
            items.RemoveAt(at);
        }

        if (items.Count != at + 1 || items[1] is not Symbol name)
            throw BadDeftype(DeftypeUsage, form.Position, "this is not a name and then a type",
                "Write a name and then the type, as in (deftype Port (Integer :min 1 :max 65535)).");
        var isPrivate = IsPrivateShape(name.Name);
        RequireIdentifier(GenericName.Bare(name.Name)[(isPrivate ? 1 : 0)..], name, "deftype");
        if (isPrivate && (distinct || GenericName.Split(name.Name).Variables.Count > 0))
            throw BadDeftype($"deftype: {name.Name} is private, so it cannot be generic or distinct", name.Position,
                "a private type is a plain name for a type", "Leave out % from the name, or :distinct and the type variables.");
        if (distinct && GenericName.Split(name.Name).Variables.Count > 0)
            throw BadDeftype("deftype: a distinct type takes no type variables", name.Position,
                "a distinct type is not generic", "Leave out :distinct for a generic alias, or the variables for a distinct type.");
        if (distinct && (BuiltInType.All.ContainsKey(name.Name) || BuiltinType.TryFind(name.Name, out _)))
            throw BadDeftype($"deftype: {name.Name} is the name of a built-in type", name.Position,
                "a type has this name already", "Give the distinct type a name of its own.");
        MatchArg.RequireResult(items[^1], isResult: false);
        return (name, doc?.Value, items[^1], distinct);
    }

    private static EvalException BadDeftype(string message, SourcePosition at, string label, string hint) => new(message, at)
    {
        Explain = _ => new Diagnostic("Bad type declaration") { Primary = new Label(default, label), Hint = hint }
    };

    private static EvalException UnknownDeftypeWord(KeywordValue written) =>
        new($"deftype: unknown option {written.ToSyntax()}", written.Position)
        {
            Explain = _ => new Diagnostic("Unknown option")
            {
                Primary = new Label(default, $"deftype has no {written.ToSyntax()} option"),
                Hint = "For a type of its own, write :distinct, as in (deftype Meters :distinct Double).",
                Fixes = written.Position.IsKnown ? FixEdits.Renames(written.Position, written.ToSyntax(), [":distinct"]) : []
            }
        };

    /// <summary>Whether a type's name says that it stays inside the library that declares it.</summary>
    internal static bool IsPrivateShape(string name) => name.StartsWith('%');

    // A private type of the language's core, as a file of the language's own sees it.
    internal TypeExpr? SharedShape(string name) =>
        IsPrivateShape(name) && ValueWithoutRunning(name) is TypeAliasValue shared ? shared.Type : null;

    // Whether code written in a scope may name what a scope found: a private type of the language's own is only its code's.
    private bool MayName(string name, SExprBase found, Environment from)
    {
        if (!IsPrivateShape(name) || !_core.TryLookup(name, out var own) || !ReferenceEquals(own, found)) return true;
        return InLanguage(from);
    }

    // Whether a scope is one of the language's own code: the core, or one of the libraries that ship with it.
    private static bool InLanguage(Environment scope)
    {
        for (var at = scope; at is not null; at = at.Parent)
            if (at.ModuleName is { } module) return Libraries.IsReserved(module);
            else if (at.IsProgramTop) return false;
        return true;
    }

    // The names that the session has given types to, with the types, for completion.
    internal IEnumerable<(string Name, TypeExpr Type)> AliasedInSession() =>
        _aliasedTypes.Keys.Select(name => (name, Type: AliasInSession(name)))
            .Where(a => a.Type is not null).Select(a => (a.name, a.Type!));

    internal TypeExpr? AliasInSession(string name) =>
        (_replScope ?? _global).TryLookup(name, out var value) && value is TypeAliasValue alias
        && MayName(name, value, _replScope ?? _global) ? alias.Type : null;

    // A type or record that the session has declared, by its name.
    internal TypeExpr? TypeInSession(string name) => AliasInSession(name)?.Named(name)
        ?? (_recordTypes.TryGetValue(name, out var record) ? Declaring(new RunRecord(name, record), record.Use) : null);

    internal Symbol EvalDeftype(List form, Environment env)
    {
        var (full, doc, written, distinct) = ReadDeftype(form);
        if (distinct) return EvalDefrecord(DistinctTypes.AsRecord(form), env);
        var (name, variables) = (GenericName.Bare(full), GenericName.Split(full.Name).Variables);
        RequireBindable(name, env);
        var read = TypeSyntax.Read(written, symbol => variables.Contains(symbol.Name)
            ? new TypeVariable(symbol.Name)
            : TypeNamedBy(symbol, env), keyword => ConstraintNamedBy(keyword, env));
        // A library's private name means nothing to whoever calls it, so what it stands for is shown.
        var shownAsWritten = IsPrivateShape(name.Name) && InLanguage(env);
        var type = variables.Count > 0 ? new GenericType(name.Name, variables, read)
            : shownAsWritten ? read
            : read.Named(name.Name);
        env.Define(name.Name, new TypeAliasValue(name.Name, type, doc) { DefinedAt = name.Position });
        _aliasedTypes[name.Name] = true;
        return name;
    }
}
