using static Lispish.FormPart;

namespace Lispish;

/// <summary>
/// The parts that the descriptors of the special forms are made of. A part is written as in a signature: ["name..."], any
/// number of them; "[name]", one that may be left out.
/// </summary>
internal static class CoreFormParts
{
    // A form of the language evaluates its values itself, so they are marked as that.
    public static FormPart Value(string written) => FormPart.Value(written) with { ByForm = true };

    public static FormPart Argument(string written) => Value(written) with { GivenToMember = true };

    public static FormPart NameOrValue(string written) => Value(written) with { Special = PartSpecial.NameOrValue };

    public static FormPart Type(string written) => Data(written) with { Special = PartSpecial.TypeName };

    public static FormPart Template(string written) => Code(written) with { Special = PartSpecial.Template };

    public static FormPart Place(string written) => Value(written) with { Special = PartSpecial.Place };

    public static FormPart Deferred(string written) => Code(written) with { IsDeferred = true };

    /// <summary>A part that is a list made of the parts given.</summary>
    // Where there are more items than parts, the parts start again, as the names and values of let do.
    public static FormPart Group(string written, params FormPart[] parts) =>
        Data(written) with { Parts = parts, StartsAgain = true };

    /// <summary>The bindings of let and using, whose names are bound after them.</summary>
    public static FormPart Bindings(FormPart value) =>
        Group("vector of names and values", Binds("name") with { BoundAfterNext = true, BoundAs = "let name" }, value) with { PassesOnBinds = true };

    /// <summary>A list that starts with the word, of which there may be any number, wherever they are written.</summary>
    public static FormPart AnyClause(string head, params FormPart[] after) =>
        FormPart.Clause(head, after) with { Repeats = true };

    /// <summary>An option, which is what is written after the keyword, and is taken as it is written.</summary>
    public static FormPart Option(string keyword) => FormPart.Option(keyword, PartRole.Data);

    /// <summary>A list of names that are bound in what follows it, as the parameters of a macro are.</summary>
    public static FormPart NameList(string written) => Binds(written) with { Special = PartSpecial.NameList };

    // The docstring that may be written before the parameters of defn. It is passed over where something else is there.
    public static FormPart Docstring => Data("[doc]") with { Optional = false, Special = PartSpecial.Docstring };

    // (:meta entry...), where a definition takes it.
    public static FormPart Meta => AnyClause(":meta", Data("[entry...]"));

    // The parameters of a function, where (name default) may be written after &optional and &key.
    public static FormPart Parameters(string written) => NameList(written) with
    {
        Parts = [Group("[parameter...]", Data("name"), Deferred("default"))]
    };

    // ---- the members of defclass, definterface, reify and defunion-types

    private static readonly FormPart Attributes = AnyClause(":meta",
        Group("[attribute...]", Data("type"), Code("[argument...]")));

    private static readonly FormPart MemberParameters = Binds("vector of parameters") with
    {
        Parts = [Group("[parameter...]", Data("name"), Data("[type...]"), Attributes)]
    };

    // (Name (this parameter...) [ReturnType] [(:meta ...)] body...)
    public static readonly FormPart Method = Group("[member...]",
        Data("name"), MemberParameters, Attributes, Deferred("[body...]"));

    private static FormPart Accessor(string kind) => AnyClause(kind, MemberParameters, Deferred("[body...]"));

    private static readonly FormPart[] Declared =
    [
        AnyClause("method", Data("name"), MemberParameters, Data("returns"), Attributes, Deferred("[body...]")),
        AnyClause("static", Data("name"), MemberParameters, Data("returns"), Attributes, Deferred("[body...]")),
        AnyClause("constructor", MemberParameters, Attributes, AnyClause(":base", Code("[argument...]")), Deferred("[body...]")),
        AnyClause("property", Data("name"), Attributes, Accessor("get"), Accessor("set"), Accessor("init"), Data("[type...]")),
        AnyClause("event", Data("name"), Attributes, Accessor("add"), Accessor("remove"), Data("[type...]")),
        AnyClause("field", Data("[rest...]"))
    ];

    // The clauses that hold members, with what a clause that extends may hold besides, and the members written bare.
    private static FormPart[] MembersAnd(params FormPart[] extending) =>
    [
        Attributes,
        AnyClause(":extends", [Data("type"), .. extending, .. Declared, Method]),
        AnyClause(":implements", [Data("type"), .. Declared, Method]),
        .. Declared
    ];

    /// <summary>The parts given, then the members of a type.</summary>
    public static FormPart[] WithMembers(string member, params FormPart[] first) =>
        [.. first, .. MembersAnd(), Method with { Name = member, Optional = true, IsBody = true }];

    /// <summary>The parts of reify, which alone has arguments for the base class's constructor in a clause.</summary>
    public static FormPart[] ReifyParts =>
    [
        .. MembersAnd(AnyClause(":args", Argument("[argument...]"))),
        Method with { Name = "clause", Optional = true, IsBody = true }
    ];

    /// <summary>A catch clause of try. The values a pattern gives for properties are evaluated to match against.</summary>
    public static readonly FormPart Catch = AnyClause("catch",
        Group("pattern", Data("type") with { Special = PartSpecial.TypeName }, Code("[property and value...]")) with { Special = PartSpecial.TypeName },
        Binds("name") with { BoundAs = "caught error" }, Code("[body...]"));

    public static readonly FormPart Finally = AnyClause("finally", Code("[body...]"));
}
