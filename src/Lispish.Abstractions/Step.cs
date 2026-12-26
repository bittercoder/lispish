namespace Lispish;

/// <summary>
/// What a form's evaluation comes to: its value, or an expression to be evaluated in its place. The expression is in
/// tail position if the form was, so a form that carries on with one loops without recursing. An
/// <see cref="EvalContext"/> makes the latter, with <c>Tail</c> and <c>TailBody</c>.
/// </summary>
public readonly struct Step
{
    internal Step(SExprBase expression, object? scope) => (Expression, Scope) = (expression, scope);

    internal SExprBase Expression { get; }

    /// <summary>Where to evaluate the expression; null if it is the value.</summary>
    internal object? Scope { get; }

    /// <summary>The form comes to this value.</summary>
    public static Step Value(SExprBase value) => new(value, null);
}
