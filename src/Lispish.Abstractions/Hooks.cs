namespace Lispish;

// What needs the evaluator to be said well. Lispish sets these as soon as it is used. Until then, as in a test of an
// extension that runs no evaluator, each says what it can from here.
internal static class Hooks
{
    /// <summary>A value as an error shows it, cut short if it is very long, and without running anything.</summary>
    public static Func<SExprBase, string> Shown { get; set; } = value => value.ToSyntax();

    /// <summary>What a refused argument's error says. It is mapped if the argument itself can be underlined.</summary>
    public static Func<Blame, bool, Diagnostic> Explain { get; set; } =
        (blame, _) => new Diagnostic(blame.Fault?.Title ?? "Type mismatch") { Hint = blame.Hint };

    /// <summary>The source of the expression that is at a position, if the source is to be had.</summary>
    public static Func<SourcePosition, string?> ExpressionAt { get; set; } = _ => null;
}
