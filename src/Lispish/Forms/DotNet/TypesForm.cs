using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (types [namespace] [:recursive] [option...]) lists the public types in a namespace, leaving out those nested in other
/// types, or with no namespace the types that can be named where it is written.
/// </summary>
internal sealed class TypesForm() : BuiltInForm("types")
{
    protected override Evaluator.SpecialForm Describe() => new("(types [namespace] [:recursive] [option...])", "Lists the types that can be named here: built in, declared and imported; :record, :union and other kinds keep those. With a .NET namespace, lists its public types, leaving out those nested in other types, and :recursive adds those of the namespaces inside it.")
    {
        CheckNames = static form => Evaluator.CheckOptionNames(
            HasNamespace(form) ? form.Rest.Rest : form.Rest, "types", HasNamespace(form) ? ["recursive"] : Kinds),
        Parts = [P.NameOrValue("namespace"), P.Value("[option...]")],
        Arity = new(0, int.MaxValue)
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        var record = context.LanguageType("dotnet-type");
        if (!HasNamespace(list)) return Step.Value(InScope(context, list.Rest, record));

        var name = NamespaceNames.Argument(context, list[1], Usage);
        var options = context.ReadOptions(list.Rest.Rest, "types", "recursive");
        var recursive = options.Flags.Contains("recursive");
        if (!DotNet.Namespaces().Contains(name))
            throw new EvalException($"Unknown .NET namespace: {name}", list.Position);

        var found = DotNet.PublicTypes()
            .Where(t => t.Namespace == name || recursive && t.Namespace?.StartsWith(name + ".", StringComparison.Ordinal) == true)
            .OrderBy(DotNet.NameOfDefinition, StringComparer.Ordinal)
            .Select(t => Describe(record, t));
        return Step.Value(new List(options.Apply(found, t => t.Values[0].ToSyntax())));
    }

    private const string Usage = "types expects (types [namespace] option...)";

    private static readonly string[] Kinds = ["built-in", "record", "union", "enum", "class", "struct", "interface", "delegate"];

    private static bool HasNamespace(List form) => form.Count > 1 && form.Rest.First is not KeywordValue;

    private static List InScope(EvalContext context, List written, RecordType record)
    {
        var options = context.ReadOptions(written, "types", Kinds);
        var asked = options.Flags.Where(Kinds.Contains).ToHashSet();
        var found = context.TypesInScope()
            .Where(t => asked.Count == 0 || asked.Contains(t.Kind))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => new RecordValue(record,
                [new Symbol(t.Name), t.Space is null ? NilValue.Instance : new Symbol(t.Space), new KeywordValue(t.Kind)]));
        return new List(options.Apply(found, t => t.Values[0].ToSyntax()));
    }

    private static RecordValue Describe(RecordType record, Type type)
    {
        var kind = KindOf(type);
        var full = DotNet.NameOfDefinition(type);
        var space = type.Namespace!;
        return new RecordValue(record,
            [new Symbol(full[(space.Length + 1)..]), new Symbol(space), new KeywordValue(kind)]);
    }

    internal static string KindOf(Type type) => type.IsEnum ? "enum"
        : type.IsValueType ? "struct"
        : type.IsInterface ? "interface"
        : type.IsSubclassOf(typeof(MulticastDelegate)) ? "delegate"
        : "class";

    // Such as #<class System.Text.Encoding>, or #<record Point> for one with no namespace.
    internal static string PrintType(RecordValue type) =>
        $"#<{((KeywordValue)type.Values[2]).Name} {(type.Values[1] is NilValue ? "" : type.Values[1].ToSyntax() + ".")}{type.Values[0].ToSyntax()}>";
}
