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

    /// <summary>Code of a function that the form makes, which is run later.</summary>
    Deferred
}

// What a part of a core form is besides its role, which a form that is added has no need of yet.
internal enum PartSpecial
{
    None,

    /// A name as it is written, or else a list, which is evaluated as a value is.
    NameOrValue,

    /// A quasiquote template, where only what is unquoted is code.
    Template,

    /// What is written to: a name, or (.Member object), whose object and arguments are evaluated first.
    Place
}

// How a part is found among what is written.
internal enum PartPlacement
{
    /// By where it is written.
    Positional,

    /// A list that starts with the part's name, such as catch or :extends, wherever it is written.
    Clause,

    /// What is written after the keyword that is the part's name, such as :blame.
    Option
}

/// <summary>
/// One of the parts of a form. They are matched against what is written in the order given. What is written beyond them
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

    internal PartSpecial Special { get; init; }

    // A clause and an option are named as they are written, as in catch, :extends and :blame.
    internal PartPlacement Placement { get; init; }

    // What a list written here is made of. For a clause, it is what follows the word it starts with. For another group,
    // where there are more items than parts and none repeats, they start again, as in (name value name value). What is
    // written here other than as a list has the role.
    internal IReadOnlyList<FormPart>? Parts { get; init; }

    // For a group whose names are bound in what follows it, as the bindings of let are.
    internal bool PassesOnBinds { get; init; }

    // For the name in (let (name value) ...), which the value does not see, unless it is a function.
    internal bool BoundAfterNext { get; init; }

    // For the place of set!: writing to a member of a struct that was read from a member would change nothing.
    internal bool MemberIsWritten { get; init; }

    /// <summary>Whether it is placed by where it is written, rather than by what it starts with or follows.</summary>
    internal bool Positional => Placement == PartPlacement.Positional;

    // The factories below take a part as it is written in a signature: "name...", any number of them; "[name]", one
    // that may be left out.

    /// <summary>Code that the form evaluates when and if it chooses. See <see cref="PartRole.Code"/>.</summary>
    public static FormPart Code(string written) => Written(PartRole.Code, written);

    /// <summary>Evaluated once, before the form is run. See <see cref="PartRole.Value"/>.</summary>
    public static FormPart Value(string written) => Written(PartRole.Value, written);

    /// <summary>A value given to a .NET member. See <see cref="PartRole.Argument"/>.</summary>
    public static FormPart Argument(string written) => Written(PartRole.Argument, written);

    /// <summary>Taken as it is written. See <see cref="PartRole.Data"/>.</summary>
    public static FormPart Data(string written) => Written(PartRole.Data, written);

    /// <summary>A name that the form binds. See <see cref="PartRole.Binds"/>.</summary>
    public static FormPart Binds(string written) => Written(PartRole.Binds, written);

    /// <summary>Code that is run later, by a function the form makes. See <see cref="PartRole.Deferred"/>.</summary>
    public static FormPart Deferred(string written) => Written(PartRole.Deferred, written);

    /// <summary>
    /// A list made of the parts given, each written once, as the (name from to) of a loop. What a <see cref="Binds"/>
    /// part in it names is bound in what follows the list.
    /// </summary>
    public static FormPart Group(string name, params FormPart[] parts) =>
        Data(name) with { Parts = parts, PassesOnBinds = parts.Any(p => p.Role == PartRole.Binds) };

    /// <summary>
    /// A list that starts with the word, wherever it is written, such as (then result). It may be left out, and be
    /// written once; set <see cref="Optional"/> or <see cref="Repeats"/> for otherwise.
    /// </summary>
    public static FormPart Clause(string head, params FormPart[] parts) =>
        new(head) { Placement = PartPlacement.Clause, Optional = true, Parts = parts };

    /// <summary>
    /// What is written after a keyword, such as the step of :by step. It may be left out. The role says what is done
    /// with what follows the keyword.
    /// </summary>
    public static FormPart Option(string keyword, PartRole role) =>
        new(keyword) { Placement = PartPlacement.Option, Role = role, Optional = true };

    private static FormPart Written(PartRole role, string written)
    {
        var optional = written.StartsWith('[');
        var name = optional ? written[1..^1] : written;
        var repeats = name.EndsWith("...", StringComparison.Ordinal);
        return new FormPart(repeats ? name[..^3] : name) { Role = role, Optional = optional, Repeats = repeats };
    }
}
