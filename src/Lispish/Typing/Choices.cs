namespace Lispish;

// The sets of values that C# code takes, each written once for its signature, its check and its error.
internal static class Choices
{
    public static readonly ValuesType SharingModes = Keywords("off", "warn", "strict");

    public static readonly ValuesType TypeModes = Keywords("strict", "loose");

    public static readonly ValuesType ErrorModes = Keywords("fail", "continue");

    public static readonly ValuesType ChannelPolicies = Keywords("drop", "slide");

    public static readonly ValuesType IsolationLevels = Keywords("snapshot", "serializable");

    public static readonly ValuesType Confidences = Keywords("certain", "likely", "suggestion");

    public static readonly ValuesType Effects = Keywords("pure", "reads", "effects");

    /// <summary>The values as they are written.</summary>
    public static string[] Written(this ValuesType set) => [.. set.Values.Select(v => v.Value.ToSyntax())];

    /// <summary>The values as a sentence names them: <c>:a, :b or :c</c>.</summary>
    public static string Spelled(this ValuesType set) => Suggest.Join(set.Written(), "or");

    private static ValuesType Keywords(params string[] names) =>
        new(open: false, [.. names.Select(n => new TypeValue(new KeywordValue(n)))]);
}
