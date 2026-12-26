namespace Lispish;

// Error text that depends on the evaluator. Lispish sets these in a module initializer. The defaults apply when no
// evaluator is loaded, as in a unit test of an extension.
internal static class Hooks
{
    // Truncates long values and does not realise lazy sequences.
    public static Func<SExprBase, string> Shown { get; set; } = value => value.ToSyntax();

    // The flag is true if the argument's own expression can be underlined.
    public static Func<Blame, bool, Diagnostic> Explain { get; set; } =
        (blame, _) => new Diagnostic(blame.Fault?.Title ?? "Type mismatch") { Hint = blame.Hint };

    // The source text of the expression at a position, or null if the source is not available.
    public static Func<SourcePosition, string?> ExpressionAt { get; set; } = _ => null;
}
