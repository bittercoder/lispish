namespace Lispish;

/// <summary>
/// The parts that the descriptors of the special forms are made of. A part is written as in a signature: "name...", any
/// number of them; "[name]", one that may be left out.
/// </summary>
internal static class CoreFormParts
{
    public static FormPart Code(string written) => Written(PartRole.Code, written);

    public static FormPart Value(string written) => Written(PartRole.Value, written);

    public static FormPart Argument(string written) => Written(PartRole.Argument, written);

    public static FormPart Data(string written) => Written(PartRole.Data, written);

    public static FormPart Binds(string written) => Written(PartRole.Binds, written);

    public static FormPart NameOrValue(string written) => Value(written) with { Special = PartSpecial.NameOrValue };

    public static FormPart Template(string written) => Code(written) with { Special = PartSpecial.Template };

    public static FormPart Place(string written) => Value(written) with { Special = PartSpecial.Place };

    public static FormPart Deferred(string written) => Written(PartRole.Deferred, written);

    private static FormPart Written(PartRole role, string written)
    {
        var optional = written.StartsWith('[');
        var name = optional ? written[1..^1] : written;
        var repeats = name.EndsWith("...", StringComparison.Ordinal);
        return new FormPart(repeats ? name[..^3] : name) { Role = role, Optional = optional, Repeats = repeats };
    }

    /// <summary>A part that is a list made of the parts given.</summary>
    public static FormPart Group(string written, params FormPart[] parts) => Data(written) with { Parts = parts };

    /// <summary>The bindings of let and using, whose names are bound after them.</summary>
    public static FormPart Bindings(FormPart value) =>
        Group("list of names and values", Binds("name") with { BoundAfterNext = true }, value) with { PassesOnBinds = true };

    /// <summary>A list that starts with the word, of which there may be any number, wherever they are written.</summary>
    public static FormPart Clause(string head, params FormPart[] after) =>
        new(head) { Placement = PartPlacement.Clause, Optional = true, Repeats = true, Parts = after };

    /// <summary>An option, which is what is written after the keyword, and is taken as it is written.</summary>
    public static FormPart Option(string keyword) =>
        new(keyword) { Placement = PartPlacement.Option, Role = PartRole.Data, Optional = true };

    // The parameters of a function, where (name default) may be written after &optional and &key.
    public static FormPart Parameters(string written) => Binds(written) with
    {
        Parts = [Group("[parameter...]", Data("name"), Deferred("default"))]
    };

    // ---- the members of defclass, definterface, reify and defunion-types

    private static readonly FormPart Attributes = Clause(":attributes",
        Group("[attribute...]", Data("type"), Code("[argument...]")));

    private static readonly FormPart MemberParameters = Binds("list of parameters") with
    {
        Parts = [Group("[parameter...]", Data("name"), Data("[type...]"), Attributes)]
    };

    // (Name (this parameter...) [ReturnType] [(:attributes ...)] body...)
    public static readonly FormPart Method = Group("[member...]",
        Data("name"), MemberParameters, Attributes, Deferred("[body...]"));

    private static FormPart Accessor(string kind) => Clause(kind, MemberParameters, Deferred("[body...]"));

    private static readonly FormPart[] Declared =
    [
        Clause("method", Data("name"), MemberParameters, Data("returns"), Attributes, Deferred("[body...]")),
        Clause("static", Data("name"), MemberParameters, Data("returns"), Attributes, Deferred("[body...]")),
        Clause("constructor", MemberParameters, Attributes, Clause(":base", Code("[argument...]")), Deferred("[body...]")),
        Clause("property", Data("name"), Attributes, Accessor("get"), Accessor("set"), Accessor("init"), Data("[type...]")),
        Clause("event", Data("name"), Attributes, Accessor("add"), Accessor("remove"), Data("[type...]")),
        Clause("field", Data("[rest...]"))
    ];

    // The clauses that hold members, with what a clause that extends may hold besides, and the members written bare.
    private static FormPart[] MembersAnd(params FormPart[] extending) =>
    [
        Attributes,
        Clause(":extends", [Data("type"), .. extending, .. Declared, Method]),
        Clause(":implements", [Data("type"), .. Declared, Method]),
        .. Declared
    ];

    /// <summary>The parts given, then the members of a type.</summary>
    public static FormPart[] WithMembers(string member, params FormPart[] first) =>
        [.. first, .. MembersAnd(), Method with { Name = member, Optional = true }];

    /// <summary>The parts of reify, which alone has arguments for the base class's constructor in a clause.</summary>
    public static FormPart[] ReifyParts =>
    [
        .. MembersAnd(Clause(":args", Argument("[argument...]"))),
        Method with { Name = "clause", Optional = true }
    ];

    /// <summary>A catch clause of try. The values a pattern gives for properties are evaluated to match against.</summary>
    public static readonly FormPart Catch = Clause("catch",
        Group("pattern", Data("type"), Code("[property and value...]")),
        Binds("name"), Code("[body...]"));

    public static readonly FormPart Finally = Clause("finally", Code("[body...]"));
}
