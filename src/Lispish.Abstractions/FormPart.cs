namespace Lispish;

/// <summary>
/// What a part of a form is, to the passes that walk code without running it: which parts have their macros expanded,
/// and where an await can be written.
/// </summary>
public enum PartRole
{
    /// <summary>
    /// Code that the form evaluates when and if it chooses, as often as it likes, or in a scope of its own. An await
    /// there is refused.
    /// </summary>
    Code,

    /// <summary>
    /// Evaluated once, before the form is run, in the order written and where the form is written, so it does not see
    /// the names the form binds. An await can be written there.
    /// </summary>
    Value,

    /// <summary>Taken as written, such as a name, a type or quoted data.</summary>
    Data,

    /// <summary>A name, or a list of parameters or patterns, whose names are bound in what follows it.</summary>
    Binds
}

/// <summary>What kind of thing a form defines by name, which editors show it as. See <c>FormPart.Defines</c>.</summary>
public enum DefinitionKind
{
    Value,
    Function,
    Macro,

    /// <summary>A function or pattern that more is added to later.</summary>
    Generic,

    /// <summary>What is added to a generic function.</summary>
    Method,
    Record,
    Class,
    Interface,

    /// <summary>A name that import gives to a type.</summary>
    TypeAlias
}

// What a part of a core form is besides its role, which a form that is added has no need of yet.
internal enum PartSpecial
{
    None,

    /// A keyword that may be left out before parts that must be written, as :explicit of defconversion.
    Flag,

    /// A name as it is written, or else a list, which is evaluated as a value is.
    NameOrValue,

    /// A quasiquote template, where only what is unquoted is code.
    Template,

    /// What is written to: a name, or (.Member object), whose object and arguments are evaluated first.
    Place,

    // The rest only editing help asks about: nothing that runs code tells them apart.

    /// A list of names, such as parameters, rather than one name.
    NameList,

    /// A name, or a vector or map pattern that takes a value apart.
    Pattern,

    /// Data that names a type.
    TypeName,

    /// Data in which nothing is a name in scope.
    Quoted,

    /// A keyword or a word that is written as the part's name is, as a macro's shape may ask for.
    Literal,

    /// A string that may be left out though parts that must be written follow it, as the doc of defn.
    Docstring,

    /// Names and values bound in turn, with modifiers among them, as in the bindings of for.
    Modified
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
public sealed record FormPart
{
    public FormPart(string Name) => this.Name = Name;

    /// <summary>What an error calls it, as in "if needs a test".</summary>
    public string Name { get; init; }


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

    // What a signature calls it where that is not its name, as for what is written after a macro's option.
    internal string? Shown { get; init; }

    /// <summary>
    /// Whether it is the body of the form, which editors and the formatter indent under it, with what is written before
    /// it further in. A part that repeats and is called body is one unless this says otherwise.
    /// </summary>
    public bool IsBody
    {
        internal get => _isBody ?? (Repeats && Name == "body");
        init => _isBody = value;
    }

    private readonly bool? _isBody;

    // What the form defines by the name written here, where it is written; null for any other part. See Defines.
    internal DefinitionKind? Defined { get; init; }

    // The rest of what only editing help asks of a part: nothing that runs code reads it.

    // What completion calls a name that the part binds, where that is more than a name or a parameter.
    internal string? BoundAs { get; init; }

    // For a Value of a form of the language, which evaluates it itself when it comes to it, and so may let it see what
    // was bound before it, as do and using do. It is only an async function that evaluates it first.
    internal bool ByForm { get; init; }

    // For a Value given to a .NET member, where a cast also says which type the member is given.
    internal bool GivenToMember { get; init; }

    // For Code of a function that the form makes, which is run later.
    internal bool IsDeferred { get; init; }

    // For a group whose parts are written over and over in one list, as (name value name value).
    internal bool StartsAgain { get; init; }

    // A clause and an option are named as they are written, as in catch, :extends and :blame.
    internal PartPlacement Placement { get; init; }

    // What a list written here is made of. For a clause, it is what follows the word it starts with. What is written
    // here other than as a list has the role.
    internal IReadOnlyList<FormPart>? Parts { get; init; }

    // For a group whose names are bound in what follows it, as the bindings of let are.
    internal bool PassesOnBinds { get; init; }

    // Whether a macro's shape wrote the group as a vector or as a list; null for any other part.
    internal bool? ShapedAsVector { get; init; }

    private bool BindsNames => PassesOnBinds || Special == PartSpecial.NameList || Role == PartRole.Binds && Parts is not null;

    // Whether it may be written as a vector: it binds names, or a macro's shape wrote it as one.
    internal bool IsBindingList => ShapedAsVector == true || BindsNames;

    // Whether it has to be. A list is left where a shape wrote one, as for a clause that binds a name.
    internal bool IsVector => ShapedAsVector ?? BindsNames;

    // For the name in (let (name value) ...), which the value does not see, unless it is a function.
    internal bool BoundAfterNext { get; init; }

    // For a BoundAfterNext name that a function written as its value cannot call, as in the bindings of loop.
    internal bool HiddenFromOwnValue { get; init; }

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

    /// <summary>Taken as it is written. See <see cref="PartRole.Data"/>.</summary>
    public static FormPart Data(string written) => Written(PartRole.Data, written);

    /// <summary>A name that the form binds. See <see cref="PartRole.Binds"/>.</summary>
    public static FormPart Binds(string written) => Written(PartRole.Binds, written);

    /// <summary>
    /// A name that the form defines where it is written, as define does, rather than only in what follows it in the
    /// form. It is bound as a <see cref="Binds"/> part is, and editors list it as the kind of thing given.
    /// </summary>
    public static FormPart Defines(string written) => Defines(written, DefinitionKind.Value);

    /// <summary>The same, saying what kind of thing is defined.</summary>
    public static FormPart Defines(string written, DefinitionKind kind) =>
        Binds(written) with { Defined = kind };

    /// <summary>
    /// A list made of the parts given, each written once, as the [name from to] of a loop. What a <see cref="Binds"/>
    /// part in it names is bound in what follows the list.
    /// </summary>
    public static FormPart Group(string name, params FormPart[] parts) =>
        Data(name) with { Parts = parts, PassesOnBinds = parts.Any(p => p.Role == PartRole.Binds || p.PassesOnBinds) };

    /// <summary>
    /// One list in which the parts given are written over and over, as in (name value name value). Each time round is
    /// one <see cref="FormCall"/> of <see cref="FormCall.EachInside"/>. Every one of the parts is written each time.
    /// </summary>
    public static FormPart Tuples(string name, params FormPart[] parts) =>
        Group(name, parts) with { StartsAgain = true };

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
