namespace Lispish;

// The one line that an editor's problem card opens with. Names are in backticks, which the card shows as code.
internal static class Headlines
{
    public static string MustBe(string subject, TypeExpr type, string? described, SExprBase? given = null) =>
        given is NilValue && !Admit.Accepts(NilValue.Instance, type)
            ? $"{Named(subject)} cannot be nil"
            : $"{Named(subject)} must be {described ?? Wanted(type)}";

    public static string MustReturn(string function, TypeExpr type, string? described, SExprBase given) =>
        given is NilValue && !Admit.Accepts(NilValue.Instance, type)
            ? $"{Named(function)} must not return nil"
            : $"{Named(function)} must return {described ?? Wanted(type)}";

    // A name is code; what is said of a part of a value, such as "item 1 of n", starts the sentence.
    public static string Named(string subject) =>
        subject.Contains(' ') ? char.ToUpperInvariant(subject[0]) + subject[1..] : $"`{subject}`";

    // What a built-in says it wants, where that reads as part of a sentence.
    public static string? Needs(string function, string expected) =>
        expected.StartsWith("a ", StringComparison.Ordinal) || expected.StartsWith("an ", StringComparison.Ordinal)
            ? $"`{function}` needs {expected}"
            : expected.Length > 0 && char.IsUpper(expected[0]) && expected.All(char.IsLetterOrDigit)
                ? $"`{function}` needs {Inference.Article(expected)}"
                : null;

    private static string Wanted(TypeExpr type)
    {
        var choices = type is UnionType union ? union.Choices.ToList() : [type];
        var phrases = choices.Where(c => !c.Equals(TypeExpr.Nil)).Select(Plain).ToList();
        if (phrases.Contains(null)) return $"of type `{type}`";
        if (choices.Contains(TypeExpr.Nil)) phrases.Add("nil");
        return Suggest.Join(phrases!, "or");
    }

    private static string? Plain(TypeExpr type) => type switch
    {
        NamedType { Name: "Seq", Arguments.Count: 0 } => "a sequence",
        NamedType { Arguments.Count: 0 } named when char.IsUpper(named.Name[0]) && !named.Name.Contains('.') =>
            Inference.Article(named.Name),
        DeclaredType { IsRecord: true } record => Inference.Article(record.Name),
        _ => null
    };
}
