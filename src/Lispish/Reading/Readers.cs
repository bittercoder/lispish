namespace Lispish;

/// <summary>The readers.</summary>
internal static class Readers
{
    public static Parser.SExpressionReader Lispish { get; } = new Parser.SExpressionReader();
}
