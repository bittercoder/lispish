namespace Lispish;

/// <summary>What the errors of more than one form are made with.</summary>
internal static class FormErrors
{
    /// <summary>Where a part of a form was written, or else where the form was.</summary>
    public static SourcePosition PartOrForm(SExprBase part, List form) =>
        part.Position.IsKnown ? part.Position : form.Position;

    /// <summary>The check of a form that takes exactly one argument.</summary>
    public static FormCheck OneArgument(string name) => (_, form) =>
    {
        if (form.Count != 2) throw Evaluator.Misshapen($"{name} takes exactly one argument", form);
    };
}
