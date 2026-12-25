namespace Lispish;

/// <summary>
/// What a part of a form is, to the passes that walk code without running it: which parts have their macros expanded,
/// and where an await can be written.
/// </summary>
public enum PartRole
{
    /// <summary>
    /// Code that the form evaluates when and if it chooses, as often as it likes, or in a scope of its own. An await
    /// there is refused, unless the form has a way of its own to wait.
    /// </summary>
    Code,

    /// <summary>
    /// Evaluated once, in the order written, before the form does anything that depends on it. An await can be written
    /// there, and is waited for before the form is run.
    /// </summary>
    Value,

    /// <summary>A <see cref="Value"/> given to a .NET member, where a cast also says which type the member is given.</summary>
    Argument,

    /// <summary>Taken as written, such as a name, a type or quoted data.</summary>
    Data,

    /// <summary>A name, or a list of parameters or patterns, whose names are bound in what follows it.</summary>
    Binds,

    /// <summary>A name as it is written, or else a list, which is evaluated as a <see cref="Value"/> is.</summary>
    NameOrValue,

    /// <summary>Code of a function that the form makes, which is run later.</summary>
    Deferred,

    /// <summary>A quasiquote template, where only what is unquoted is code.</summary>
    Template,

    /// <summary>
    /// What is written to: a name, or (.Member object), whose object and arguments are evaluated first.
    /// </summary>
    Place
}

/// <summary>
/// One of the parts of a form. They are matched against what is written in the order given, but for those with a
/// <see cref="Head"/> or a <see cref="Keyword"/>, which may be written anywhere among them. What is written beyond them
/// is taken as <see cref="PartRole.Data"/>.
/// </summary>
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

    /// <summary>What it is to the passes that walk code.</summary>
    public PartRole Role { get; init; }

    /// <summary>
    /// For a clause: the symbol or keyword that the list starts with, such as catch or :extends.
    /// </summary>
    public string? Head { get; init; }

    /// <summary>For an option: the keyword it is written after, as in :blame name.</summary>
    public string? Keyword { get; init; }

    /// <summary>
    /// What a list written here is made of. Where there are more items than parts and none repeats, they start again,
    /// as in (name value name value). What is written here other than as a list has the <see cref="Role"/>.
    /// </summary>
    public IReadOnlyList<FormPart>? Parts { get; init; }

    // For the name in (let (name value) ...), which the value does not see, unless it is a function.
    internal bool BoundAfterNext { get; init; }

    // For the place of set!: writing to a member of a struct that was read from a member would change nothing.
    internal bool MemberIsWritten { get; init; }

    /// <summary>Whether it is placed by where it is written, rather than by what it starts with or follows.</summary>
    internal bool Positional => Head is null && Keyword is null;
}
