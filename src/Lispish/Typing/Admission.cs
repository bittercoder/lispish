namespace Lispish;

// How an argument reaches a parameter.
internal enum Way { Exact, Derived, Converted }

// Which ways a parameter or record field lets an argument arrive, as :filter or :strict says.
internal sealed record Admission(bool Exact, bool Derived, bool Converted)
{
    internal static readonly string[] Options = ["strict", "filter"];

    private static readonly string[] Ways = [":exact", ":derived", ":converted"];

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
        for (var i = at + 2; i < items.Length; i += 2)
        {
            var option = (KeywordValue)items[i];
            if (first is not null)
                throw Bad($":{option.Name} cannot be written with another option", option, "this is a second option",
                    "Write :strict or :filter, and only once.");
            first = option;
            if (i + 1 == items.Length)
                throw Bad($":{option.Name} takes a value", option, "no value follows this",
                    option.Name == "strict" ? "Write :strict true." : "Write the ways to let in, as in :filter [:exact :derived].");
            said = option.Name == "strict" ? Strict(items[i + 1], option) : Filter(items[i + 1], option);
        }

        return said is { Exact: true, Derived: true, Converted: true } ? null : said;
    }

    private static Admission? Strict(SExprBase value, KeywordValue option) => value switch
    {
        BooleanValue flag => flag == BooleanValue.True ? new Admission(true, true, false) : null,
        _ => throw Bad($":strict takes true or false, got {value.ToSyntax()}", At(value, option), "this is not true or false",
            "Write :strict true to take no converted arguments.")
    };

    private static Admission Filter(SExprBase value, KeywordValue option)
    {
        var written = value switch
        {
            KeywordValue one => [one],
            _ => BindingList.Items(value)?.ToArray()
        };
        if (written is not { Length: > 0 })
            throw Bad($":filter takes {Suggest.Join(Ways)}, or a vector of them, got {value.ToSyntax()}", At(value, option),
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
        var sized = named.Name != "Integer" && found is not null && found != typeof(byte) && found != typeof(decimal)
            && found != typeof(System.Numerics.BigInteger) && DotNet.WholeTypes.Contains(found);
        if (Exact && (named.Name is "Number" or "Any" or "Seq" or "Function" || found is { IsAbstract: true } || sized && !Derived))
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
        IntValue or BigIntValue => name == "Integer",
        RecordValue record => record.Type.Name == name,
        DotNetObject { Value: { } held } => TypeRules.Find(name) == held.GetType(),
        _ => Blame.TypeName(value) == name || Evaluator.TypeOf(value) is Symbol own && own.Name == name
    };

    private static SExprBase At(SExprBase value, SExprBase option) => value.Position.IsKnown ? value : option;

    internal static EvalException Bad(string message, SExprBase at, string label, string hint) =>
        new(message, at.Position)
        {
            Explain = _ => new Diagnostic("Bad filter") { Primary = new Label(default, label), Hint = hint }
        };
}
