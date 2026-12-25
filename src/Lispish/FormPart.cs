namespace Lispish;

/// <summary>One of the parts of a form, in the order they are written.</summary>
/// <param name="Name">What an error calls it, as in "if needs a test".</param>
public sealed record FormPart(string Name)
{
    // Not the same words as a form's WrittenParts. Writing one of these is refused before the form is run, even where
    // the number of parts is right. Those are only looked for once something has failed, and include other names for a
    // part, such as expr, which are too likely to be a variable's to refuse.
    /// <summary>The word for it in the signature, where writing that word before the part is a mistake to point out.</summary>
    public string? Word { get; init; }

    /// <summary>Whether it may be left out. No part that must be written may follow one that may be left out.</summary>
    public bool Optional { get; init; }

    /// <summary>Whether any number of them may be written. Only one part of a form may repeat.</summary>
    public bool Repeats { get; init; }
}
