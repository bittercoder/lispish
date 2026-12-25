namespace Lispish;

/// <summary>What a form does with what is written for one of its parts.</summary>
public enum PartRole
{
    /// <summary>Not said yet.</summary>
    Unstated,

    /// <summary>Evaluated, if the form comes to it.</summary>
    Evaluated,

    /// <summary>Taken as it is written.</summary>
    Literal,

    /// <summary>A name that the form binds.</summary>
    Binds
}

/// <summary>One of the parts of a form, in the order they are written.</summary>
/// <param name="Name">What an error calls it, as in "if needs a test".</param>
public sealed record FormPart(string Name)
{
    /// <summary>The word for it in the signature, where writing that word before the part is a mistake to point out.</summary>
    public string? Word { get; init; }

    /// <summary>Whether it may be left out. Only the last parts of a form may.</summary>
    public bool Optional { get; init; }

    /// <summary>Whether any number of them may be written.</summary>
    public bool Repeats { get; init; }

    /// <summary>What the form does with it.</summary>
    public PartRole Role { get; init; }
}
