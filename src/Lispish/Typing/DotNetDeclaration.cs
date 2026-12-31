namespace Lispish;

/// <summary>A <c>(declare-dotnet ...)</c> as it is written, with its shape checked and no name of .NET looked up.</summary>
internal sealed record DotNetDeclaration(Symbol Type, DotNetDeclaration.Clause Whole, IReadOnlyList<DotNetDeclaration.Clause> Members)
{
    /// <summary>What a type line or a <c>(member ...)</c> says.</summary>
    internal sealed record Clause(
        Symbol? Member, IReadOnlyList<(Symbol Name, SExprBase? Type)>? Parameters, string? Effect, string? Of);

    /// <summary>A <c>(declare-dotnet-assembly "Name" :versions "[1.0,2.0)")</c>.</summary>
    internal sealed record AssemblyRule(string Name, string Versions)
    {
        /// <summary>Whether the file's declarations are of the assembly as it is loaded, or it is not loaded.</summary>
        public bool Holds => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName())
            .FirstOrDefault(a => a.Name == Name) is not { Version: { } version }
            || PackageVersions.Allows(Versions, version.ToString());
    }

    public const string Usage = "(declare-dotnet Type :effect effect (member name [parameter...] :effect effect)...)";
    public const string AssemblyUsage = "(declare-dotnet-assembly \"name\" :versions \"[1.0,2.0)\")";

    public static readonly string[] Effects = [":pure", ":reads", ":effects"];

    public static DotNetDeclaration Read(List form)
    {
        var items = form.ToArray();
        if (items.Length < 2 || items[1] is not Symbol type)
            throw Wrong(items.Length < 2 ? form : items[1], form, "a .NET type's name goes here",
                "Write the type and then what it does, as in (declare-dotnet System.Math :effect :pure).");

        var members = new System.Collections.Generic.List<Clause>();
        var options = new System.Collections.Generic.List<SExprBase>();
        foreach (var item in items.Skip(2))
        {
            if (item is not List list) options.Add(item);
            else if (list is { Count: >= 2, First: Symbol { Name: "member" } } && list[1] is Symbol name)
            {
                var rest = list.Skip(2).ToList();
                IReadOnlyList<(Symbol, SExprBase?)>? parameters = null;
                if (rest.Count > 0 && rest[0] is VectorValue vector)
                {
                    parameters = [.. vector.Items.Select(p => Parameter(p, form))];
                    rest.RemoveAt(0);
                }

                members.Add(ReadOptions(name, parameters, rest, form));
            }
            else
                throw Wrong(list, form, "this is not a member",
                    "Write (member name :effect :pure), with [parameter...] after the name for one overload.");
        }

        return new DotNetDeclaration(type, ReadOptions(null, null, options, form), members);
    }

    public static AssemblyRule Assembly(List form)
    {
        var items = form.ToArray();
        if (items is [_, StringValue name, KeywordValue { Name: "versions" }, StringValue versions]
            && versions.Value.Trim() is ['[' or '(', .., ']' or ')'])
            return new AssemblyRule(name.Value, versions.Value);
        throw Wrong(items.Length > 1 ? items[^1] : form, form, "this is not a name and a range of versions",
            "Write the assembly and the versions described, as in "
            + "(declare-dotnet-assembly \"Wolverine.Http\" :versions \"[3.0,4.0)\").", AssemblyUsage);
    }

    /// <summary>The lines it gives, of the types that there are.</summary>
    public IEnumerable<MemberLine> Lines(Func<string, Type?> named)
    {
        if (named(Type.ToSyntax()) is not { } type) yield break;
        type = DotNetDeclarations.Definition(type);
        if (Whole.Effect is not null) yield return new MemberLine(type, null, null, Whole.Effect, null);
        foreach (var member in Members)
            yield return new MemberLine(type, member.Member!.Name,
                member.Parameters is null
                    ? null
                    : [.. member.Parameters.Select(p => (p.Name.Name, p.Type is Symbol written ? named(written.ToSyntax()) : null))],
                member.Effect, member.Of);
    }

    private static (Symbol, SExprBase?) Parameter(SExprBase written, List form) => written switch
    {
        Symbol name => (name, null),
        List { Count: 3, First: Symbol name } list when list[1] is KeywordValue { Name: "type" } => (name, list[2]),
        _ => throw Wrong(written, form, "this is not a parameter", "Write a name, or (name :type Type).")
    };

    private static Clause ReadOptions(
        Symbol? member, IReadOnlyList<(Symbol Name, SExprBase? Type)>? parameters, IReadOnlyList<SExprBase> options,
        List form)
    {
        string? effect = null, of = null;
        for (var i = 0; i < options.Count; i += 2)
        {
            if (options[i] is not KeywordValue { Name: "effect" or "returns" or "doc" } key)
                throw Wrong(options[i], form, "this is not an option", "The options are :effect, :returns and :doc.");
            if (i + 1 == options.Count)
                throw Wrong(options[i], form, "nothing follows this", $"Write a value after :{key.Name}.");
            if (key.Name != "effect") continue;
            var value = options[i + 1];
            if (value is KeywordValue { Name: "pure" or "reads" or "effects" } word) effect = word.Name;
            else if (value is List { Count: 2, First: Symbol { Name: "of" } } list && list[1] is Symbol function
                     && parameters?.Any(p => p.Name.Name == function.Name) == true)
                (effect, of) = ("pure", function.Name);
            else
                throw Wrong(value, form, "this is not an effect",
                    "Write :pure, :reads or :effects, or (of f) where f is one of the member's [parameters].");
        }

        return new Clause(member, parameters, effect, of);
    }

    private static EvalException Wrong(SExprBase at, List form, string label, string hint, string usage = Usage)
    {
        var position = at.Position.IsKnown ? at.Position : form.Position;
        return new EvalException(usage, position)
        {
            Explain = _ => new Diagnostic("Bad .NET declaration")
            {
                Primary = new Label(default, label),
                Hint = hint
            }
        };
    }
}
