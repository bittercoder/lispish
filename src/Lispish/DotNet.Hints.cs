namespace Lispish;

internal static partial class DotNet
{
    private static EvalException UnknownType(string name, SourcePosition at) =>
        new($"Unknown .NET type: {name}", at)
        {
            Explain = _ => new Diagnostic("Unknown .NET type")
            {
                Primary = new Label(default, $"no type is named {name}"),
                Hint = Suggest.DidYouMean(TypesNamed(name[(name.LastIndexOf('.') + 1)..]))
            }
        };

    // The full names of the types with a short name, those of System first.
    private static IReadOnlyList<string> TypesNamed(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => !a.IsDynamic)
        .SelectMany(ExportedTypes)
        .Where(t => !t.IsNested && !t.IsGenericType && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
        .Select(t => t.FullName!)
        .Distinct()
        .OrderBy(n => !n.StartsWith("System.", StringComparison.Ordinal))
        .ThenBy(n => n.Length)
        .ThenBy(n => n, StringComparer.Ordinal)
        .Take(3)
        .ToList();
}
