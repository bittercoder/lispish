namespace Lispish;

/// <summary>
/// The forms as one text sees them: where the text defines the name of a host's form, the name means what the text
/// defines. Editing help looks forms up here. The names are asked for only where a host's form is met.
/// </summary>
internal sealed class FormsInText(FormRegistry forms, Func<HashSet<string>> defines)
{
    private HashSet<string>? _defined;

    public static FormsInText Of(string text, FormRegistry forms, Syntax? syntax = null) =>
        new(forms, () => Defining.Names(text, syntax ?? Syntax.Of(text)));

    public Evaluator.SpecialForm? Find(string name) =>
        forms.Find(name) is { } form && !(form.FromHost && (_defined ??= defines()).Contains(name)) ? form : null;
}
