using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// The forms as one text sees them: where the text defines the name of a form that is not reserved, the name means what
/// the text defines. Editing help looks forms up here. The names are asked for only where a form is met.
/// </summary>
internal sealed class FormsInText(FormRegistry forms, Func<HashSet<string>> defines)
{
    private HashSet<string>? _defined;

    // An editor asks of the same text many times over, so the names it defines are kept for as long as the text is.
    private static readonly ConditionalWeakTable<string, HashSet<string>> Defined = [];

    public static FormsInText Of(string text, FormRegistry forms, Syntax? syntax = null) =>
        new(forms, () => Defined.GetValue(text, t => Defining.Names(t, syntax ?? Syntax.Of(t))));

    public Evaluator.SpecialForm? Find(string name) =>
        forms.Find(name) is { } form && !IsOwn(name) ? form : null;

    /// <summary>
    /// Whether a name as written means what the text defines by it at its top level, rather than the language's: not a
    /// reserved name, nor one written with lisp/.
    /// </summary>
    public bool IsOwn(string written) =>
        !Evaluator.IsReserved(written) && (_defined ??= defines()).Contains(written);
}
