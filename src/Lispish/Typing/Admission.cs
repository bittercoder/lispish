namespace Lispish;

// How an argument reaches a parameter.
internal enum Way { Exact, Derived, Converted }

// What :accepts adds: a value of the type is made into one for the parameter by the converter, or, where there is none,
// by an :explicit defconversion or .NET operator.
internal sealed record Acceptance(SExprBase Written, SExprBase? Converter)
{
    public required TypeExpr Type { get; init; }

    // Null where the program is only read.
    public SExprBase? Function { get; init; }
}

// Which arguments a parameter or record field lets in, as :filter, :strict, :rejects or :accepts says.
internal sealed record Admission(bool Exact, bool Derived, bool Converted)
{
    internal static readonly string[] Options = ["strict", "filter", "rejects", "accepts"];

    private static readonly string[] Ways = [":exact", ":derived", ":converted"];

    public IReadOnlyList<Acceptance> Accepts { get; init; } = [];

    // The first conversion of :accepts whose type takes the value. A where test of that type is not run.
    public Acceptance? Accepting(SExprBase value)
    {
        foreach (var acceptance in Accepts)
            if (Admit.Accepts(value, acceptance.Type))
                return acceptance;
        return null;
    }

    // The types of :rejects, as they are written.
    public IReadOnlyList<Symbol> Rejects { get; init; } = [];

    // The :filter that is a function, as written, and what it is once the program runs.
    public SExprBase? Written { get; init; }

    public SExprBase? Function { get; init; }

    // The types of :rejects as they are read, which an import may have given other names than the ones written.
    public IReadOnlyList<TypeExpr> Rejected { get; init; } = [];

    // Whether an argument of this type is one that :rejects names.
    public bool IsRejected(SExprBase value)
    {
        if (value is NilValue) return false;
        foreach (var type in Rejected)
            // A case of a union is also of the union's type.
            if (IsExactly(value, type) || value is RecordValue { Type.Union: { } union } && NameOf(type) == union.Name)
                return true;
        return false;
    }

    // Whether the way and the type of an argument that fits can make no difference.
    public bool TakesAllThatFit => Exact && Derived && Rejected.Count == 0 && Function is null;

    // A whole number type that no argument has, as no integer is given its size.
    private static bool IsUnsizedWhole(string name) =>
        name != "Integer" && TypeRules.Find(name) is { } found && found != typeof(byte) && found != typeof(decimal)
        && found != typeof(System.Numerics.BigInteger) && DotNet.WholeTypes.Contains(found)
        && Sizes.Of(found) == IntSize.None;

    private static string? NameOf(TypeExpr type) => type switch
    {
        DeclaredType declared => declared.Name,
        GenericType generic => generic.ToString(),
        NamedType named => named.Name,
        _ => null
    };

    public bool Allows(Way way) => way switch
    {
        Way.Exact => Exact,
        Way.Derived => Derived,
        _ => Converted
    };

    internal static bool IsOption(SExprBase item) => item is KeywordValue { Name: var name } && Options.Contains(name);

    // What is written after the type of (name :type T option value...); null where nothing narrows what is let in.
    internal static Admission? Of(SExprBase parameter)
    {
        if (MetaClause.Strip(parameter).Bare is not List list || !TypeSyntax.IsAnnotated(list)) return null;
        var items = list.ToArray();
        var at = TypeSyntax.TypeAt(items);
        Admission? said = null;
        SExprBase? first = null;
        IReadOnlyList<Acceptance>? accepts = null;
        for (var i = at + 2; i < items.Length; i += 2)
        {
            var option = (KeywordValue)items[i];
            if (option.Name == "accepts")
            {
                if (accepts is not null)
                    throw Bad(":accepts is written only once", option, "this is a second :accepts",
                        "Give every conversion in one vector.");
                accepts = Accepting(i + 1 < items.Length ? items[i + 1] : null, option);
                continue;
            }

            if (first is not null)
                throw Bad($":{option.Name} cannot be written with another option", option, "this is a second option",
                    "Write one of :strict, :filter and :rejects, and only once.");
            first = option;
            if (i + 1 == items.Length)
                throw Bad($":{option.Name} takes a value", option, "no value follows this",
                    option.Name switch
                    {
                        "strict" => "Write :strict true.",
                        "rejects" => "Write the types to refuse, as in :rejects Integer.",
                        _ => "Write the ways to let in, as in :filter [:exact :derived]."
                    });
            said = option.Name switch
            {
                "strict" => Strict(items[i + 1], option),
                "rejects" => Rejecting(items[i + 1], option),
                _ => Filter(items[i + 1], option)
            };
        }

        if (said is { Exact: true, Derived: true, Converted: true, Written: null, Rejects.Count: 0 }) said = null;
        return accepts is null ? said : (said ?? new Admission(true, true, true)) with { Accepts = accepts };
    }

    private static IReadOnlyList<Acceptance> Accepting(SExprBase? value, KeywordValue option)
    {
        const string Example = "Write :accepts (:type String :converter f), with your own type and function.";
        // A list is one way, as (:type T ...) is, or one type, as (Vector Integer) is.
        var written = value is Symbol or List { IsEmpty: false, First: KeywordValue or Symbol }
            ? [value]
            : value is null ? null : BindingList.Items(value)?.ToArray();
        if (written is not { Length: > 0 })
            throw Bad(":accepts takes a type and a converter", value is null ? option : At(value, option),
                "this is not a conversion", Example);
        var found = new System.Collections.Generic.List<Acceptance>();
        foreach (var each in written)
        {
            if (each is Symbol or List { IsEmpty: false, First: Symbol })
            {
                Add(new Acceptance(each, null) { Type = TypeSyntax.Read(each) }, each);
                continue;
            }

            if (each is not List { Count: 4 } list || list[0] is not KeywordValue { Name: "type" }
                || list[2] is not KeywordValue { Name: "converter" })
                throw Bad($":accepts takes (:type T :converter f), got {each.ToSyntax()}", At(each, option),
                    "this is not a conversion", Example);
            Add(new Acceptance(list[1], list[3]) { Type = TypeSyntax.Read(list[1]) }, list[1]);
        }

        return found;

        void Add(Acceptance acceptance, SExprBase at)
        {
            if (found.Any(a => a.Type.Equals(acceptance.Type)))
                throw Bad($":accepts lists {acceptance.Type} twice", At(at, option), "this type is listed already",
                    "List each type once.");
            found.Add(acceptance);
        }
    }

    private static Admission? Strict(SExprBase value, KeywordValue option) => value switch
    {
        BooleanValue flag => flag == BooleanValue.True ? new Admission(true, true, false) : null,
        _ => throw Bad($":strict takes true or false, got {value.ToSyntax()}", At(value, option), "this is not true or false",
            "Write :strict true to take no converted arguments.")
    };

    private static Admission Rejecting(SExprBase value, KeywordValue option)
    {
        // (Vector Integer) is a type written with its items, not the two types it would be read as.
        var written = value is Symbol one ? [one]
            : value is List { IsEmpty: false, First: Symbol } ? null
            : BindingList.Items(value)?.ToArray();
        if (written is not { Length: > 0 } || !written.All(w => w is Symbol))
            throw Bad($":rejects takes a type, or a vector of types, got {value.ToSyntax()}", At(value, option),
                "this is not a type or a vector of types", "Write the types to refuse, as in :rejects Integer.");
        var names = written.Cast<Symbol>().ToArray();
        return new Admission(true, true, true) { Rejects = names, Rejected = [.. names.Select(n => TypeSyntax.Read(n))] };
    }

    // A rejected type that no argument has would refuse nothing.
    internal static void RequireArgumentType(TypeExpr type, Symbol written)
    {
        // Only a type that is told by its name can be compared with an argument's.
        if (type is DeclaredProtocol || NameOf(type) is not { } name)
            throw Bad($":rejects takes the name of a type, and {written.Name} stands for more than one", written,
                "this is not the type of any argument", "Name the types that values have, such as Integer and Double.");
        var unsized = IsUnsizedWhole(name);
        if (unsized || name is "Number" or "Any" or "Seq")
            throw Bad($":rejects {written.Name} refuses nothing, as no argument has the type {written.Name}", written,
                "no argument has this type",
                unsized ? "Write :rejects Integer to refuse every whole number, or limit the value with :min and :max."
                    : "Name the types that values have, such as Integer and Double.");
    }

    private static Admission Filter(SExprBase value, KeywordValue option)
    {
        if (value is Symbol or List) return new Admission(true, true, true) { Written = value };
        var written = value switch
        {
            KeywordValue one => [one],
            _ => BindingList.Items(value)?.ToArray()
        };
        if (written is not { Length: > 0 })
            throw Bad($":filter takes {Suggest.Join(Ways)}, a vector of them or a function, got {value.ToSyntax()}", At(value, option),
                "this is not a list of ways", "Write the ways to let in, as in :filter [:exact :derived].");
        foreach (var way in written)
            if (way is not KeywordValue keyword || !Ways.Contains(":" + keyword.Name))
                throw Bad($":filter takes {Suggest.Join(Ways)}, got {way.ToSyntax()}", At(way, option),
                    "this is not a way an argument can arrive",
                    way is KeywordValue wrong && Suggest.DidYouMeanKeyword(wrong.Name, ["exact", "derived", "converted"]) is { } meant
                        ? meant
                        : "Write the ways to let in, as in :filter [:exact :derived].");
        bool Has(string name) => written.Any(w => ((KeywordValue)w).Name == name);
        return new Admission(Has("exact"), Has("derived"), Has("converted"));
    }

    // A filter that nothing could pass is a mistake where it is written.
    internal void RequirePassable(TypeExpr type, SExprBase written)
    {
        if (Converted || Exact && Derived || type is not NamedType { Arguments.Count: 0 } named) return;
        var found = named.Name is "Integer" or "String" or "Boolean" or "Keyword" or "Char" ? typeof(string)
            : TypeRules.Find(named.Name);
        if (Exact && (named.Name is "Number" or "Any" or "Seq" or "Function" || found is { IsAbstract: true } || IsUnsizedWhole(named.Name) && !Derived))
            throw Bad($":filter :exact lets nothing in, as no value is exactly {Inference.Article(named.Name)}", written,
                "nothing can pass this filter", "Let derived types in too, as in :filter [:exact :derived].");
        if (!Exact && (!Derived || found is { IsSealed: true }))
            throw Bad($":filter lets nothing in, as nothing derives from {named.Name}", written,
                "nothing can pass this filter", "Let the type itself in too, as in :filter [:exact :derived].");
    }

    // The way of a value that the type takes as it is.
    internal static Way WayOf(SExprBase value, TypeExpr type) => IsExactly(value, type) ? Way.Exact : Way.Derived;

    private static bool IsExactly(SExprBase value, TypeExpr type) => type switch
    {
        BoundedType bounded => IsExactly(value, bounded.Type),
        WhereType where => IsExactly(value, where.Type),
        UnionType union => union.Choices.Any(c => Admit.Accepts(value, c, static (_, _) => true) && IsExactly(value, c)),
        DeclaredProtocol or IntersectionType => false,
        RunRecord run => value is RecordValue record && record.Type == run.Record,
        GenericType generic => value is RecordValue made && made.Type.Name == generic.ToString(),
        TestedType tested => value is RecordValue record && record.Type.Name == tested.Name,
        NamedType named => IsExactly(value, named.Name),
        _ => true
    };

    // A .NET or C# name of a type that Lispish calls something else.
    private static string OwnName(string name) => TypeRules.Find(name) switch
    {
        { } found when found == typeof(string) => "String",
        { } found when found == typeof(double) => "Double",
        { } found when found == typeof(decimal) => "Decimal",
        { } found when found == typeof(float) => "Single",
        { } found when found == typeof(bool) => "Boolean",
        { } found when found == typeof(char) => "Char",
        { } found when found == typeof(System.Numerics.BigInteger) => "Integer",
        _ => name
    };

    private static bool IsExactly(SExprBase value, string name) => IsOfName(value, OwnName(name));

    private static bool IsOfName(SExprBase value, string name) => value switch
    {
        NilValue => true,
        // An integer with a size is an Integer too.
        IntValue { Size: not IntSize.None and var size } => name == "Integer" || Sizes.Named(name) == size,
        IntValue or BigIntValue => name == "Integer",
        RecordValue record => record.Type.Name == name,
        DotNetObject { Value: { } held } => TypeRules.Find(name) == held.GetType(),
        _ => Blame.TypeName(value) == name || Evaluator.TypeOf(value) is Symbol own && own.Name == name
    };

    private static SExprBase At(SExprBase value, SExprBase option) => value.Position.IsKnown ? value : option;

    internal static EvalException Bad(string message, SExprBase at, string label, string hint, string? title = null) =>
        new(message, at.Position)
        {
            Explain = _ => new Diagnostic(title ?? "Bad filter") { Primary = new Label(default, label), Hint = hint }
        };
}
