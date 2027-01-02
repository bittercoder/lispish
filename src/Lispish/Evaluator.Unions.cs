namespace Lispish;

// The parts of defunion and match that are not Lispish: naming a type, reading what a .NET union holds, and making a
// union of existing types. The rest is in lib/core.
public sealed partial class Evaluator
{
    // (union-value x) is what a .NET union, such as one that C# 15's union makes, holds, or nil if it holds nothing. Anything
    // else is its own value, so it can be used on a value that may or may not be a union.
    private void DefineUnionValue() => DefineBuiltin("union-value", args => args switch
    {
        [DotNetObject { Value: { } value } wrapped] when DotNet.IsUnion(value.GetType()) =>
            DotNet.UnionContents(value) is { } contents ? DotNet.ToLispish(contents) : NilValue.Instance,
        [var other] => other,
        _ => throw EvalException.Misused("union-value expects (union-value x)")
    },
            signature: ["x"], doc: "What a .NET union holds, or nil if it holds nothing. Anything else is its own value.");

    // (instance? type x) is whether x, as the .NET value it stands for, is of the type or of one derived from it or implementing
    // it. Unlike as, it does not convert: a long is not a double or an int, and a list is not an array.
    private void DefineInstanceOf() => DefineBuiltin("instance?", args => args switch
    {
        [DotNetObject { Value: Type type }, var value] =>
            Boolean(!(value is RecordValue record && record.CannotBe(type))
                && DotNet.Natural(value) is { } natural && type.IsInstanceOfType(natural)),
        [var type, _] => throw NotA(0, "instance?", "a type, from (typeof Type)", type,
            "Write the type with typeof, as in (instance? (typeof System.String) x)."),
        _ => throw EvalException.Misused("instance? expects (instance? type x), where type is from (typeof Type)")
    },
            signature: ["type", "x"], doc: "True if x, as the .NET value it stands for, is of the type, which is from (typeof Type), or of one derived from it or implementing it. Unlike as, it does not convert.");

    // (union-missing x types) is the names of the case types of the union x that none of the types covers: each case type
    // that is not one of them, or derived from or implementing one. It is empty for anything that is not a union.
    private void DefineUnionMissing() => DefineBuiltin("union-missing", args =>
    {
        if (args is not [var value, var written])
            throw EvalException.Misused("union-missing expects (union-missing x types)");
        var covering = new System.Collections.Generic.List<Type>();
        var protocols = new System.Collections.Generic.List<ProtocolValue>();
        for (var rest = AsSequence(written, "union-missing", 1); rest.TryUncons(out var item, out rest!);)
            if (item is DotNetObject { Value: Type type }) covering.Add(type);
            else if (item is ProtocolValue protocol) protocols.Add(protocol);

        IEnumerable<string> missing = [];
        if (value is DotNetObject { Value: { } held })
        {
            if (DotNet.IsUnion(held.GetType()))
                missing = DotNet.UnionCases(held.GetType())
                    .Where(c => !covering.Any(t => t.IsAssignableFrom(c) || DotNet.HoldsEveryWhole(t, c))
                        && !protocols.Any(p => SatisfiedBy(p, c)))
                    .Select(c => c.Name);
            else if (DotNet.ClosedRoot(held.GetType()) is { } root)
                missing = DotNet.ClosedMissing(root, covering);
        }

        return missing.Reverse().Aggregate(List.Empty, (list, name) => List.Cons(new StringValue(name), list));
    },
            signature: ["x", "types"], doc: "The names of the case types of the union x that none of the types covers. It is empty for anything that is not a union.");

    // How a defunion-types is written, without finding the types that it names.
    internal static (Symbol Name, bool IsStruct, System.Collections.Generic.List<List> Members,
        System.Collections.Generic.List<Symbol> Cases) ReadDefunionTypes(List form)
    {
        if (form.Count < 3 || form[1] is not Symbol { Package: null } name)
            throw new EvalException("defunion-types expects (defunion-types Name Type...)", form.Position);

        var items = form.Rest.Rest;
        var isStruct = items is { IsEmpty: false, First: KeywordValue { Name: "struct" } };
        if (isStruct) items = items.Rest;
        var members = items.OfType<List>().Where(l => l is { IsEmpty: false, First: KeywordValue { Name: "members" } }).ToList();
        if (members.Count > 1)
            throw new EvalException("defunion: write the members of the union once, in one (:members ...)", members[1].Position);
        var symbols = new System.Collections.Generic.List<Symbol>();
        foreach (var written in items.Where(i => !members.Contains(i)))
        {
            if (written is not Symbol { Package: null } caseName)
                throw new EvalException($"defunion: expected the name of a type, got {written.ToSyntax()}", written.Position);
            if (symbols.Any(s => s.Name == caseName.Name)) throw DuplicateCaseType(caseName);
            symbols.Add(caseName);
        }

        return (name, isStruct, members, symbols);
    }

    private static EvalException DuplicateCaseType(Symbol name) =>
        Misshapen($"defunion: duplicate case type: {name.Name}", name, "this type is already a case",
            "Name each type once.");

    // (defunion-types Name Type...) makes a union type of existing types, with the name for the current scope. What
    // defunion expands to, where its cases are types.
    internal Symbol EvalDefunionTypes(List form, Environment env)
    {
        var (name, isStruct, members, symbols) = ReadDefunionTypes(form);
        RequireBindable(name, env);
        foreach (var part in name.Name.Split('.')) RequireIdentifier(part, name, "defunion");
        if (!DotNet.HasUnionTypes)
            throw new EvalException("defunion: union types over .NET types need .NET 11 or later", form.Position);

        var cases = new System.Collections.Generic.List<Type>();
        foreach (var caseName in symbols)
        {
            var type = DotNet.FindType(ExpandTypeName(caseName, env), caseName.Position);
            if (cases.Contains(type)) throw DuplicateCaseType(caseName);
            cases.Add(type);
        }

        var declaration = TypeDef.Choice(env.ModuleName ?? "", name.Name,
            () => [.. symbols.Select(s => TypeDefs.Read(s, [], symbol => MeaningIn(symbol, env)))]);
        Define(form, "defunion", () =>
        {
            var reader = new TypeReader(this, env, "defunion");
            var scope = new ClassScope();
            var (key, type) = DotNet.DefineUnion(LoadContext(), env.ModuleName, name.Name, cases, isStruct,
                members.Count == 0 ? null : builder =>
                {
                    reader.Names[name.Name] = builder;
                    return reader.ReadClass(members[0].Rest);
                },
                builder => new NamedBodies(this, EvalMethods(reader.Functions, reader.Taken, env, scope)),
                TypeSchema.Declare(declaration, DeclarationClass));
            scope.Type = type;
            Replace($"{env.ModuleName}.{name.Name}", type.Assembly);
            env.DefineAlias(name.Name, Made(key));
            env.DefineDeclaration(name.Name, declaration);
        });
        return name;
    }
}
