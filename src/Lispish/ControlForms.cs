namespace Lispish;

/// <summary>
/// The forms that choose what is evaluated.
/// </summary>
internal static class ControlForms
{
    public static Dictionary<string, Evaluator.SpecialForm> Forms => new()
    {
        ["if"] = new IfForm().Descriptor,
        ["let"] = new LetForm().Descriptor,
        ["cond"] = new CondForm().Descriptor,
        ["and"] = new AndForm().Descriptor,
        ["or"] = new OrForm().Descriptor,
        ["do"] = new DoForm().Descriptor
    };
}
