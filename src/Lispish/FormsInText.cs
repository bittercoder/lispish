namespace Lispish;

/// <summary>
/// The forms as one text sees them: where the text defines the name of a form that is not reserved, the name means what
/// the text defines. Editing help looks forms up here. The names are asked for only where a form is met.
/// </summary>
internal sealed class FormsInText(FormRegistry forms, Func<HashSet<string>> defines)
{
    private HashSet<string>? _defined;

    public static FormsInText Of(string text, FormRegistry forms, Syntax? syntax = null) =>
        new(forms, () => Defining.Names(text, syntax ?? Syntax.Of(text)));

    public Evaluator.SpecialForm? Find(string name) =>
        forms.Find(name) is { } form && !(form.Form is not { Reserved: true } && Defines(name)) ? form : null;

    /// <summary>Whether the text defines the name at its top level.</summary>
    public bool Defines(string name) => (_defined ??= defines()).Contains(name);
}
