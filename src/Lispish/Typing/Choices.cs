namespace Lispish;

// The sets of values that C# code takes, each written once for its signature, its check and its error.
internal static class Choices
{
    public static readonly ValuesType SharingModes = Keywords("off", "warn", "strict");

    public static readonly ValuesType ErrorModes = Keywords("fail", "continue");

    public static readonly ValuesType ChannelPolicies = Keywords("drop", "slide");

    public static readonly ValuesType IsolationLevels = Keywords("snapshot", "serializable");

    public static readonly ValuesType Confidences = Keywords("certain", "likely", "suggestion");

    public static bool Has(this ValuesType set, SExprBase value) => set.Values.Any(v => v.Value.Equals(value));

    /// <summary>The values as they are written.</summary>
    public static string[] Written(this ValuesType set) => [.. set.Values.Select(v => v.Value.ToSyntax())];

    /// <summary>The values as a sentence names them: <c>:a, :b or :c</c>.</summary>
    public static string Spelled(this ValuesType set) => OneOf(set.Written());

    public static string OneOf(IReadOnlyList<string> values) =>
        values.Count == 1 ? values[0] : $"{string.Join(", ", values.Take(values.Count - 1))} or {values[^1]}";

    private static ValuesType Keywords(params string[] names) =>
        new(open: false, [.. names.Select(n => new TypeValue(new KeywordValue(n)))]);
}
