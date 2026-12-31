namespace Lispish;

// (defenum Name "doc" value...) makes a .NET enum, which Name stands for in the current scope. A value is a keyword, or
// (keyword "description").
public sealed partial class Evaluator
{
    private const string DefenumUsage = "defenum expects (defenum Name \"doc\" value...)";

    internal static (Symbol Name, string? Doc, TypeValue[] Values) ReadDefenum(List form)
    {
        form = MetaClause.Take(form, form.Count > 3 && form[2] is StringValue ? 3 : 2).Left;
        var first = form.Count > 2 && form[2] is StringValue ? 3 : 2;
        if (form.Count <= first || form[1] is not Symbol { Package: null } name) throw Misshapen(DefenumUsage, form);
        RequireIdentifier(name.Name, name, "defenum");

        var values = new System.Collections.Generic.List<TypeValue>();
        var members = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var annotated in form.ToArray()[first..])
        {
            var written = MetaClause.Strip(annotated).Bare;
            var (keyword, said) = written switch
            {
                KeywordValue alone => (alone, null),
                List { Count: 2 } pair when pair.First is KeywordValue of && pair[1] is StringValue text => (of, text.Value),
                _ => throw BadValue($"defenum: a value is a keyword, or (keyword \"description\"), got {written.ToSyntax()}",
                    written.Position, "this is not a value", "Write each value as a keyword, such as :red, or (:red \"stop\").")
            };
            var member = DotNet.MemberNameOf(keyword.Name);
            if (member.Length == 0 || char.IsDigit(member[0]) || !member.All(c => c == '_' || char.IsLetterOrDigit(c)))
                throw BadValue($"defenum: {keyword.ToSyntax()} does not make a valid C# name", keyword.Position,
                    "this cannot name a member", "Start the keyword with a letter, and use letters, digits and - only.");
            if (!members.TryAdd(member, keyword.ToSyntax()))
                throw BadValue($"defenum: {keyword.ToSyntax()} is the same member of {name.Name} as {members[member]}",
                    keyword.Position, $"this is {member} too", "Leave one of them out, or give them different words.");
            values.Add(new TypeValue(keyword, said));
        }

        return (name, first == 3 ? ((StringValue)form[2]).Value : null, [.. values]);
    }

    private static EvalException BadValue(string message, SourcePosition at, string label, string hint) => new(message, at)
    {
        Explain = _ => new Diagnostic("Bad enum value") { Primary = new Label(default, label), Hint = hint }
    };

    internal Symbol EvalDefenum(List form, Environment env)
    {
        var (name, doc, values) = ReadDefenum(form);
        RequireBindable(name, env);
        var collectible = !_loadingCore && DefaultAssemblyLoadContext == AssemblyLoadContextKind.Collectible;
        var meta = new MetaSet();
        var items = form.ToArray();
        foreach (var item in items.Skip(2))
            if (MetaClause.Is(item)) ReadMeta((List)item, meta, "enum", env);
            else if (MetaClause.Strip(item) is (var bare, { } clause))
                ReadMeta(clause, meta.Member(((KeywordValue)(bare is List pair ? pair.First : bare)).Name), "enum-value", env);
        var made = Made(DotNet.DefineEnum(env.ModuleName, name.Name, values, collectible));
        env.DefineAlias(name.Name, made);
        _enumSites[made] = (doc, name.Position);
        Annotate(env, name.Name, meta, form.Position);
        return name;
    }
}
