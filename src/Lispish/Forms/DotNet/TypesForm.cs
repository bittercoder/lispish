using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (types namespace [:recursive] [option...]) lists the public types in a namespace, leaving out those nested in other types.
/// </summary>
internal sealed class TypesForm() : BuiltInForm("types")
{
    protected override Evaluator.SpecialForm Describe() => new("(types namespace [:recursive] [option...])", "Lists the public types in a .NET namespace, leaving out those nested in other types. :recursive adds those of the namespaces inside it.")
    {
        Check = static (context, form) => Check(context, form),
        CheckNames = static form => Evaluator.CheckOptionNames(form.Rest.Rest, "types", "recursive"),
        Parts = [P.NameOrValue("namespace"), P.Value("[option...]")],
        Arity = new(1, int.MaxValue, "namespace")
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        var name = NamespaceNames.Argument(context, list[1], Usage);
        var options = context.ReadOptions(list.Rest.Rest, "types", "recursive");
        var recursive = options.Flags.Contains("recursive");
        if (!DotNet.Namespaces().Contains(name))
            throw new EvalException($"Unknown .NET namespace: {name}", list.Position);

        var record = context.LanguageType("dotnet-type");
        var found = DotNet.PublicTypes()
            .Where(t => t.Namespace == name || recursive && t.Namespace?.StartsWith(name + ".", StringComparison.Ordinal) == true)
            .OrderBy(DotNet.NameOfDefinition, StringComparer.Ordinal)
            .Select(t => Describe(record, t));
        return Step.Value(new List(options.Apply(found, t => t.Values[0].ToSyntax())));
    }

    private const string Usage = "types expects (types namespace option...)";

    private static void Check(EvalContext context, List list)
    {
        if (list.Count < 2) throw context.Misshapen(Usage, list);
    }

    private static RecordValue Describe(RecordType record, Type type)
    {
        var kind = type.IsEnum ? "enum"
            : type.IsValueType ? "struct"
            : type.IsInterface ? "interface"
            : type.IsSubclassOf(typeof(MulticastDelegate)) ? "delegate"
            : "class";
        var full = DotNet.NameOfDefinition(type);
        var space = type.Namespace!;
        return new RecordValue(record,
            [new Symbol(full[(space.Length + 1)..]), new Symbol(space), new KeywordValue(kind)]);
    }

    // Such as #<class System.Text.Encoding>.
    internal static string PrintType(RecordValue type) =>
        $"#<{((KeywordValue)type.Values[2]).Name} {type.Values[1].ToSyntax()}.{type.Values[0].ToSyntax()}>";
}
