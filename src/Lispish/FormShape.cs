namespace Lispish;

/// <summary>
/// How a form is written, which is all that editing help needs to know of one. A special form's descriptor gives it.
/// </summary>
internal sealed class FormShape
{
    public FormShape(IReadOnlyList<FormPart> parts, IReadOnlyList<FormPart>? signatureParts, FormLayout layout)
    {
        Parts = parts;
        SignatureParts = signatureParts;
        Layout = layout;
        Body = BodyOf(signatureParts ?? parts);
        NamesAt = FirstNames(parts);
    }

    public IReadOnlyList<FormPart> Parts { get; }

    /// <summary>The parts of a form whose first is written as a list, where that is another way to write it.</summary>
    public IReadOnlyList<FormPart>? SignatureParts { get; }

    /// <summary>The parts that what is written is to be matched against, given whether its first argument is a list.</summary>
    public IReadOnlyList<FormPart> PartsFor(bool listFirst) => listFirst && SignatureParts is { } signature ? signature : Parts;

    /// <summary>Whether the form's signature writes a parameter for each of its parts, in their order.</summary>
    public bool OneParameterPerPart { get; init; }

    /// <summary>How its arguments are broken over lines.</summary>
    public FormLayout Layout { get; }

    /// <summary>
    /// How many arguments are written before what is laid out as a body, or null where the form has none and its
    /// arguments line up.
    /// </summary>
    public int? Body { get; }

    /// <summary>
    /// Which argument is the first list of names, such as parameters or bindings, counted from 1; 0 where there is none.
    /// Such a list is not coloured as a call.
    /// </summary>
    public int NamesAt { get; }

    /// <summary>The body of a form, or of a clause, of these parts.</summary>
    public static int? BodyOf(IReadOnlyList<FormPart>? parts)
    {
        var before = 0;
        foreach (var part in parts ?? [])
        {
            if (!part.Positional) continue;
            if (part.IsBody) return before;
            before++;
        }

        return null;
    }

    private static int FirstNames(IReadOnlyList<FormPart> parts)
    {
        var at = 0;
        foreach (var part in parts)
        {
            if (!part.Positional) continue;
            at++;
            if (part.Special == PartSpecial.NameList || part.PassesOnBinds) return at;
        }

        return 0;
    }
}
