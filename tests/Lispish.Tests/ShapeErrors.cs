namespace Lispish.Tests;

internal static class ShapeErrors
{
    /// <summary>What an editor is told of a form in a program that defines some names.</summary>
    public static EvalException? ShapeError(this Evaluator evaluator, List form, IReadOnlyCollection<string> defined) =>
        evaluator.ShapeError(form, evaluator.DefinedBy(defined),
            form is { IsEmpty: false, First: Symbol head } && defined.Contains(head.Name));
}
