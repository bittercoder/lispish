using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (namespaces [namespace] [:recursive] [option...]) lists the namespaces directly inside one, or the top level ones.
/// </summary>
internal sealed class NamespacesForm() : BuiltInForm("namespaces")
{
    protected override Evaluator.SpecialForm Describe() => new("(namespaces [namespace] [:recursive] [option...])", "Lists the .NET namespaces directly inside one, or the top level ones. :match \"text\", :skip n and :limit n narrow the list.")
    {
        CheckNames = static form => Evaluator.CheckOptionNames(form.Rest.IsEmpty || form.Rest.First is KeywordValue ? form.Rest : form.Rest.Rest, "namespaces", "recursive"),
        Parts = [P.NameOrValue("[namespace]"), P.Value("[option...]")],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        var rest = list.Rest;
        string? parent = null;
        if (!rest.IsEmpty && rest.First is not KeywordValue)
        {
            parent = NamespaceNames.Argument(context, rest.First, "namespaces expects (namespaces [namespace] option...)");
            rest = rest.Rest;
        }

        var options = context.ReadOptions(rest, "namespaces", "recursive");
        var recursive = options.Flags.Contains("recursive");
        var all = DotNet.Namespaces();
        if (parent is not null && !all.Contains(parent))
            throw new EvalException($"Unknown .NET namespace: {parent}", list.Position);

        var prefix = parent is null ? "" : parent + ".";
        var found = all
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.Length > prefix.Length
                && (recursive || n.IndexOf('.', prefix.Length) < 0))
            .Order(StringComparer.Ordinal)
            .Select(n => new Symbol(n));
        return Step.Value(new List(options.Apply(found, n => n.Name)));
    }
}
