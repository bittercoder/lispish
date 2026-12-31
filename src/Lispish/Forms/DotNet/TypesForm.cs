using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (types [namespace] [:recursive] [option...]) lists the public types in a namespace, leaving out those nested in other
/// types, or with no namespace the types that can be named where it is written.
/// </summary>
internal sealed class TypesForm() : BuiltInForm("types")
{
    protected override Evaluator.SpecialForm Describe() => new("(types [namespace-or-module] [:recursive] [option...])", "Lists the types that can be named here: built in, declared and imported; :record, :union and other kinds keep those. With a module, lists the types that it exports. With a .NET namespace, lists its public types, leaving out those nested in other types, and :recursive adds those of the namespaces inside it.")
    {
        CheckNames = static form => Evaluator.CheckOptionNames(
            Filters(HasNamespace(form) ? form.Rest.Rest : form.Rest).Options, "types",
            form is { Count: > 1 } && form[1] is Symbol space && DotNet.Children(space.Name).Count > 0 ? [.. DotNetKinds, "recursive"] : Kinds),
        Parts = [P.NameOrValue("namespace"), P.Value("[option...]")],
        Arity = new(0, int.MaxValue)
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        var record = context.LanguageType("dotnet-type");
        if (!HasNamespace(list)) return Step.Value(InScope(context, context.TypesInScope(), list.Rest, record));
        if (list[1] is Symbol module && context.TypesExported(module.Name) is { } exported)
            return Step.Value(InScope(context, exported, list.Rest.Rest, record));

        var name = NamespaceNames.Argument(context, list[1], Usage);
        var (written, implementing, field) = Filters(list.Rest.Rest);
        var options = context.ReadOptions(written, "types", [.. DotNetKinds, "recursive"]);
        var kinds = options.Flags.Where(Kinds.Contains).ToHashSet();
        var target = implementing is null ? null : context.ImplementedType(implementing);
        var recursive = options.Flags.Contains("recursive");
        if (!DotNet.Namespaces().Contains(name))
            throw new EvalException($"Unknown .NET namespace: {name}", list.Position);

        var found = DotNet.PublicTypes()
            .Where(t => t.Namespace == name || recursive && t.Namespace?.StartsWith(name + ".", StringComparison.Ordinal) == true)
            .Where(t => kinds.Count == 0 || kinds.Contains(KindOf(t)))
            .Where(t => target is null || Evaluator.Implements(t, target))
            .Where(t => field is null || DotNet.HasValueMember(t, field.Name))
            .OrderBy(DotNet.NameOfDefinition, StringComparer.Ordinal)
            .Select(t => Describe(record, t));
        return Step.Value(new List(options.Apply(found, t => t.Values[0].ToSyntax())));
    }

    private const string Usage = "types expects (types [namespace] option...)";

    internal static readonly string[] Kinds = ["built-in", "record", "union", "enum", "alias", "class", "struct", "interface", "delegate"];

    // The kinds that a .NET type can be.
    internal static readonly string[] DotNetKinds = ["class", "struct", "interface", "enum", "delegate"];

    // The options without :implementing and :with, and what they give.
    private static (List Options, SExprBase? Implementing, KeywordValue? Field) Filters(List written)
    {
        var (first, implementing) = Evaluator.SplitOption(written, "implementing", "types");
        var (options, field) = Evaluator.SplitOption(first, "with", "types");
        return field is null or KeywordValue
            ? (options, implementing, (KeywordValue?)field)
            : throw new EvalException($"types: :with expects the name of a field, such as :total, got {field.ToSyntax()}", field.Position)
            {
                Explain = _ => new Diagnostic("Wrong type")
                {
                    Primary = new Label(default, "this is not a keyword"),
                    Hint = "Write the field as a keyword, as in (types :with :total)."
                }
            };
    }

    private static bool HasNamespace(List form) => form.Count > 1 && form.Rest.First is not KeywordValue;

    private static List InScope(EvalContext context, IEnumerable<(string Name, string? Space, string Kind)> types, List written,
        RecordType record)
    {
        var (rest, implementing, field) = Filters(written);
        var options = context.ReadOptions(rest, "types", Kinds);
        var asked = options.Flags.Where(Kinds.Contains).ToHashSet();
        var target = implementing is null ? null : context.ImplementedType(implementing);
        var found = types
            .Where(t => asked.Count == 0 || asked.Contains(t.Kind))
            .Where(t => target is null && field is null || context.TypePasses(t.Name, t.Kind, target, field?.Name))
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
