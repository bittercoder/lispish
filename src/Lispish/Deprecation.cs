namespace Lispish;

/// <summary>Why a name is not one to write any more.</summary>
/// <param name="Status">"obsolete" for an old form, which is refused, or "deprecated" for a name that still works.</param>
/// <param name="Advice">What to write instead, as prose with names in backticks.</param>
public sealed record Retirement(string Status, string Advice);

/// <summary>
/// What <c>(deprecate name :since "version" :use replacement)</c> says of a definition. The replacement is a name, or
/// words that say what to do instead. The version of a built-in is Lispish's, and otherwise the program's own.
/// </summary>
internal sealed record Deprecation(string Name, string Since, SExprBase? Use, bool BuiltIn)
{
    /// <summary>The name to write instead, if that is what <see cref="Use"/> is.</summary>
    public string? Replacement => (Use as Symbol)?.ToSyntax();

    private static readonly AsyncLocal<Deprecation?> Pretended = new();

    private static readonly Lazy<IReadOnlyDictionary<string, Deprecation>> Core =
        new(() => In(Lispish.Core.Definitions, builtIn: true));

    /// <summary>Whether the language's own library deprecates any name.</summary>
    public static bool AnyOfCore => Pretended.Value is not null || Core.Value.Count > 0;

    /// <summary>What the language's own library deprecates, if it is this name.</summary>
    public static Deprecation? OfCore(string name) =>
        Pretended.Value is { } pretended && pretended.Name == name ? pretended : Core.Value.GetValueOrDefault(name);

    /// <summary>
    /// For tests, as the library may deprecate nothing: has it deprecate this in what this thread goes on to do and
    /// start, until it is given null.
    /// </summary>
    internal static void PretendCore(Deprecation? deprecation) => Pretended.Value = deprecation;

    /// <summary>What the top level of a file deprecates, by name, without running any of it.</summary>
    public static IReadOnlyDictionary<string, Deprecation> In(IEnumerable<SExprBase> forms, bool builtIn = false)
    {
        var found = new Dictionary<string, Deprecation>(StringComparer.Ordinal);
        foreach (var form in forms)
        {
            if (form is not List { Count: >= 2, First: Symbol { Package: null, Name: "deprecate" } } list
                || list[1] is not Symbol name)
                continue;
            var parts = list.ToArray();
            SExprBase? Option(string word)
            {
                for (var i = 2; i + 1 < parts.Length; i += 2)
                    if (parts[i] is KeywordValue keyword && keyword.Name == word) return parts[i + 1];
                return null;
            }

            if (Option("since") is StringValue since)
                found[name.ToSyntax()] = new Deprecation(name.ToSyntax(), since.Value, Option("use"), builtIn);
        }

        return found;
    }

    public Retirement Retirement()
    {
        var instead = Use switch
        {
            StringValue text => $" Use {text.Value} instead.",
            Symbol symbol => $" Use `{symbol.ToSyntax()}` instead.",
            _ => ""
        };
        return new("deprecated", $"Deprecated since {(BuiltIn ? "Lispish " : "")}{Since}.{instead}");
    }

    public string Message(string written)
    {
        var instead = Use switch
        {
            StringValue text => $": use {text.Value} instead",
            Symbol symbol => $": use {symbol.ToSyntax()} instead",
            _ => ""
        };
        return $"'{written}' is deprecated since {(BuiltIn ? "Lispish " : "")}{Since}{instead}";
    }
}
