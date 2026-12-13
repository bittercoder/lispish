using System.Reflection;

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

    private static EvalException UnknownMember(Type type, string name, bool isStatic, SourcePosition at, string message) =>
        new(message, at)
        {
            Explain = _ => new Diagnostic("Unknown member")
            {
                Text = $"{NameOf(type)} has no public {(isStatic ? "static" : "instance")} member named {name}.",
                Hint = MemberHint(type, name, isStatic)
            }
        };

    private static string? MemberHint(Type type, string name, bool isStatic)
    {
        var flags = BindingFlags.Public
            | (isStatic ? BindingFlags.Static | BindingFlags.FlattenHierarchy : BindingFlags.Instance);
        var names = type.GetMembers(flags)
            .Where(m => m is FieldInfo { IsSpecialName: false } or PropertyInfo or EventInfo
                or MethodInfo { IsSpecialName: false })
            .Select(m => m.Name)
            .Distinct()
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Suggest.DidYouMean(Suggest.Similar(name, names))
            ?? (names.Count == 0 ? null : $"Its members are {Suggest.Join(names)}.");
    }

    private const int MaxSignatures = 10;

    private static EvalException NoneTakes(
        string message, string name, IReadOnlyList<SExprBase> args, IEnumerable<MethodBase> methods) =>
        new(message, default)
        {
            Explain = _ =>
            {
                var signatures = methods.Select(Parameters).Distinct().Order(StringComparer.Ordinal).ToList();
                if (signatures.Count > MaxSignatures)
                    signatures = [.. signatures.Take(MaxSignatures), $"and {signatures.Count - MaxSignatures} more"];
                return new Diagnostic("No method takes these arguments")
                {
                    ExpectedIntro = $"{name} can be given:",
                    Expected = signatures.Count == 0 ? null : string.Join('\n', signatures),
                    ActualIntro = "But it was given:",
                    Actual = $"({string.Join(' ', args.Select(Blame.TypeName))})"
                };
            }
        };

    private static string Parameters(MethodBase method) => "(" + string.Join(' ', method.GetParameters()
        .Where(p => !IsOutOnly(p))
        .Select(p => Blame.TypeName(ValueType(p)))) + ")";
}
