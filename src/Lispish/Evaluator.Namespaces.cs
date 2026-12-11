namespace Lispish;

public sealed partial class Evaluator
{
    private RecordType _typeType = null!;

    private void DefineNamespaces()
    {
        _typeType = new RecordType("dotnet-type", ["name", "namespace", "kind"], this) { Printer = PrintType };
        _global.DefineType(_typeType);
        DefineRecordPredicateAndAccessors(_typeType, _global);
    }

    // (namespaces [namespace] [:recursive]) lists the namespaces directly inside one, or the top level ones.
    private List EvalNamespaces(List list, Environment env)
    {
        var rest = list.Rest;
        string? parent = null;
        if (!rest.IsEmpty && rest.First is not KeywordValue)
        {
            parent = NamespaceArgument(rest.First, env, "namespaces expects (namespaces [namespace] option...)");
            rest = rest.Rest;
        }

        var recursive = ReadRecursive(rest, "namespaces");
        var all = DotNet.Namespaces();
        if (parent is not null && !all.Contains(parent))
            throw new EvalException($"Unknown .NET namespace: {parent}", list.Position);

        var prefix = parent is null ? "" : parent + ".";
        var found = all
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.Length > prefix.Length
                && (recursive || n.IndexOf('.', prefix.Length) < 0))
            .Order(StringComparer.Ordinal)
            .Select(n => (SExprBase)new Symbol(n));
        return new List([..found]);
    }

    // (types namespace [:recursive]) lists the public types in a namespace, leaving out those nested in other types.
    private List EvalTypes(List list, Environment env)
    {
        const string usage = "types expects (types namespace option...)";
        if (list.Count < 2) throw new EvalException(usage, list.Position);

        var name = NamespaceArgument(list[1], env, usage);
        var recursive = ReadRecursive(list.Rest.Rest, "types");
        if (!DotNet.Namespaces().Contains(name))
            throw new EvalException($"Unknown .NET namespace: {name}", list.Position);

        var found = DotNet.PublicTypes()
            .Where(t => t.Namespace == name || recursive && t.Namespace?.StartsWith(name + ".", StringComparison.Ordinal) == true)
            .OrderBy(DotNet.NameOfDefinition, StringComparer.Ordinal)
            .Select(t => (SExprBase)Describe(t));
        return new List([..found]);
    }

    // A namespace is written as it is, or computed by a call such as (first (namespaces System)).
    private string NamespaceArgument(SExprBase argument, Environment env, string usage)
    {
        var value = argument is List { IsEmpty: false } ? Eval(argument, env) : argument;
        return value is Symbol { Package: null } symbol ? symbol.Name : throw new EvalException(usage, argument.Position);
    }

    private static bool ReadRecursive(List options, string form)
    {
        var recursive = false;
        foreach (var option in options)
        {
            if (option is not KeywordValue { Name: "recursive" })
                throw new EvalException($"{form}: unknown option {option.ToSyntax()}", option.Position);
            recursive = true;
        }

        return recursive;
    }

    private RecordValue Describe(Type type)
    {
        var kind = type.IsEnum ? "enum"
            : type.IsValueType ? "struct"
            : type.IsInterface ? "interface"
            : type.IsSubclassOf(typeof(MulticastDelegate)) ? "delegate"
            : "class";
        var full = DotNet.NameOfDefinition(type);
        var space = type.Namespace!;
        return new RecordValue(_typeType,
            [new Symbol(full[(space.Length + 1)..]), new Symbol(space), new KeywordValue(kind)]);
    }

    // Such as #<class System.Text.Encoding>.
    private static string PrintType(RecordValue type) =>
        $"#<{((KeywordValue)type.Values[2]).Name} {type.Values[1].ToSyntax()}.{type.Values[0].ToSyntax()}>";
}
