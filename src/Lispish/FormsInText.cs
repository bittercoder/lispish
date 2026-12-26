using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// The forms as one text sees them: where the text defines the name of a form that is not reserved, the name means what
/// the text defines. Editing help looks forms up here. The names are asked for only where a form is met.
/// </summary>
internal sealed class FormsInText(
    FormRegistry forms, Func<HashSet<string>> defines,
    Func<Dictionary<string, Evaluator.SpecialForm?>>? macros = null)
{
    private Dictionary<string, Evaluator.SpecialForm?>? _macros;
    private HashSet<string>? _defined;

    // An editor asks of the same text many times over, so the names it defines are kept for as long as the text is.
    private static readonly ConditionalWeakTable<string, HashSet<string>> Defined = [];

    public static FormsInText Of(string text, FormRegistry forms, Syntax? syntax = null) =>
        new(forms, () => Defined.GetValue(text, t => Defining.Names(t, syntax ?? Syntax.Of(t))),
            () => MacroShapes.In(text, syntax));

    /// <summary>The forms as they are seen where there is no text of a program's own.</summary>
    public static FormsInText Of(FormRegistry forms) => new(forms, () => []);

    /// <summary>
    /// What a name means here that says how a call of it is written, for every tool to ask: a macro that declares its
    /// shape, one of the text's own, one given by another file or the session, or one of the library; or else a form.
    /// A macro's has <see cref="Evaluator.SpecialForm.FromMacro"/> set.
    /// </summary>
    public Evaluator.SpecialForm? Find(string name)
    {
        _macros ??= macros?.Invoke();
        if (_macros is not null && _macros.TryGetValue(name, out var own) && own is not null) return own;
        if (forms.Macros?.Invoke(name) is { } given) return given;
        if (IsOwn(name)) return null;
        return forms.Find(name)
            ?? (forms.Taken?.Invoke(name) == true ? null : forms.Declared(name) ?? MacroShapes.OfLibrary(name));
    }

    /// <summary>The same, for a name that is part of a longer text, of which a string is made only if it may be one.</summary>
    public Evaluator.SpecialForm? Find(ReadOnlySpan<char> name)
    {
        _macros ??= macros?.Invoke();
        return forms.Find(name) is not null || forms.Macros is not null || MacroShapes.IsLibrary(name) || forms.Declares(name)
            || _macros?.GetAlternateLookup<ReadOnlySpan<char>>().ContainsKey(name) == true
            ? Find(name.ToString())
            : null;
    }

    /// <summary>
    /// Whether a name as written means what the text defines by it at its top level, rather than the language's: not a
    /// reserved name, nor one written with lisp/.
    /// </summary>
    public bool IsOwn(string written) =>
        !Evaluator.IsReserved(written) && (_defined ??= defines()).Contains(written);
}
