namespace Lispish;

// The filters of types and names that go by type: :implementing, :with, :accepting and :returning.
public sealed partial class Evaluator
{
    // The options without :name and what follows it, which is null where it is not written.
    internal static (List Options, SExprBase? Value) SplitOption(List options, string name, string form)
    {
        var items = options.ToArray();
        var at = Array.FindIndex(items, i => i is KeywordValue keyword && keyword.Name == name);
        if (at < 0) return (options, null);
        if (at + 1 == items.Length)
            throw new EvalException($"{form}: :{name} needs a value", items[at].Position)
            {
                Explain = _ => new Diagnostic("Missing value")
                {
                    Primary = new Label(default, "nothing is written after this"),
                    Hint = $"Write what to look for after :{name}."
                }
            };
        return (new List([.. items[..at], .. items[(at + 2)..]]) { Position = options.Position }, items[at + 1]);
    }

    // The .NET type that :implementing names: an interface or a base class.
    internal Type ImplementedType(SExprBase written, Environment env)
    {
        var (named, scope) = TypeWritten(written, env);
        if (named is Symbol symbol)
        {
            if (scope.TryLookupType(symbol.Name, out var record)) return record.ClrType();
            if (DotNet.TryFindType(ExpandTypeName(symbol, scope), out var type)) return type;
        }

        throw new EvalException($"types: {written.ToSyntax()} is not an interface or a class", written.Position)
        {
            Explain = _ => new Diagnostic("Unknown type")
            {
                Primary = new Label(default, "no interface or class has this name"),
                Hint = "Write the name of a .NET interface or class in full, with its namespace."
            }
        };
    }

    // The field that :with names.
    internal string AskedField(SExprBase written, Environment env) =>
        Eval(written, env) is KeywordValue field
            ? field.Name
            : throw new EvalException($"types: :with expects the name of a field, such as :total, got {written.ToSyntax()}", written.Position)
            {
                Explain = _ => new Diagnostic("Wrong type")
                {
                    Primary = new Label(default, "this is not a keyword"),
                    Hint = "Write the field as a keyword, as in (types :with :total)."
                }
            };

    // Whether a type that can be named where types is written passes :implementing and :with.
    internal bool TypePasses(string name, string kind, Environment env, Type? implementing, string? field)
    {
        var clr = env.TryLookupAlias(name, out var full) && DotNet.TryFindType(full, out var found) ? found : null;
        var record = kind == "record" && env.TryLookupType(name, out var declared) ? declared : null;
        // A record's class is made when it is first needed, and one with no members implements only what every record does.
        if (implementing is not null
            && !(record is { Members: not null } && DotNet.Implements(record.ClrType(), implementing)
                 || kind == "union" && FindUnion(name, env) is { } shared
                     && shared.Cases.Any(c => c.Members is not null && DotNet.Implements(c.ClrType(), implementing))
                 || clr is not null && DotNet.Implements(clr, implementing)))
            return false;
        if (field is null) return true;
        if (record is not null) return record.Fields.Contains(field);
        if (clr is not null) return DotNet.HasValueMember(clr, field);
        if (kind == "union" && FindUnion(name, env) is { } union) return union.Cases.Any(c => c.Fields.Contains(field));
        return kind == "alias" && env.TryLookup(name, out var value) && value is TypeAliasValue alias
            && ComputedTypes.ShapeOf(alias.Type) is { } shape && shape.Entries.Any(e => e.Key == field);
    }

    // How far a parameter or result type is from the one asked for, the least being exact; null where it is no match.
    // A parameter of Any or Object takes everything, so it says nothing of the function and does not count.
    private static int? Distance(TypeExpr? declared, TypeExpr asked, bool accepting)
    {
        if (declared is null) return null;
        var known = TypeSubstitution.WithoutNil(TypeSubstitution.Of(declared, _ => TypeExpr.Any));
        if (known.Equals(TypeExpr.Any)) return null;
        if (known.ToString() == asked.ToString()) return 0;
        // Object takes everything but nil, so it says as little of a function as Any does.
        if (accepting && known is NamedType { Name: "Object" }) return null;
        // What never returns gives no value of any type.
        if (!accepting && known is NamedType { Name: "Nothing" }) return null;
        var (from, to) = accepting ? (asked, known) : (known, asked);
        if (from is DeclaredType { Record.Union: { } union } && to.ToString() == union.Name) return 1;
        return Relations.Fits(from, to) ? 1 : null;
    }

    // The distance of the closest way of calling a name that takes, or gives, the type; null where none does.
    private int? DistanceOf(string name, Environment env, TypeExpr asked, bool accepting)
    {
        if (FormOf(name) is not null || !env.TryLookup(name, out var value)) return null;
        IEnumerable<TypeExpr?> types = value switch
        {
            // What a function of the program's declares is already read as the types that it names.
            ClosureValue closure => accepting
                ? closure.Types?.Each.Select(t => t?.Type) ?? []
                : [closure.Returns?.Type],
            BuiltinFunction or GenericFunction => accepting
                ? TypedSignaturesOf(name, env).SelectMany(s => s.Parameters.Select(p => p.Type))
                : TypedSignaturesOf(name, env).Select(s => s.Result),
            _ => []
        };
        return types.Select(t => Distance(t, asked, accepting)).Min();
    }
}
