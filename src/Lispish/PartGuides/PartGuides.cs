namespace Lispish;

/// <summary>
/// What signature help says of the parts of special forms, macros and functions that have a syntax of their own, by the
/// name that is called. Each file beside this one has the guides of one kind of part.
/// </summary>
internal sealed partial class PartGuides(IEnumerable<(string Form, PartGuide Part)> guides)
{
    private readonly ILookup<string, PartGuide> _byForm = guides.ToLookup(g => g.Form, g => g.Part, StringComparer.Ordinal);

    /// <summary>The guides of the language and its libraries.</summary>
    public static PartGuides Library { get; } = new(
    [
        .. ParameterLists(),
        .. Bindings(),
        .. Clauses(),
        .. TypeDefinitions(),
        .. QueryOptions(),
        .. Flows(),
        .. SmallLanguages(),
    ])
    { OfTheLibrary = true };

    /// <summary>Whether these are of the language's names, so that a session's own use of one has none of them.</summary>
    public bool OfTheLibrary { get; init; }

    public IEnumerable<string> Forms => _byForm.Select(g => g.Key);

    // A function of a module is called by whatever alias it was required as.
    public IReadOnlyList<PartGuide> Of(string form) =>
        [.. _byForm[form.Length > 1 ? form[(form.LastIndexOf('/') + 1)..] : form]];
}
