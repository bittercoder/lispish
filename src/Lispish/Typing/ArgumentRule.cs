namespace Lispish;

/// <summary>What a rule says of the arguments of a call.</summary>
public enum RuleKind
{
    /// <summary>The names may be given only when another argument matches.</summary>
    Only,

    /// <summary>The names have to be given when another argument matches.</summary>
    Require,

    /// <summary>The name takes fewer values when another argument matches.</summary>
    Limit,

    /// <summary>One of the names is given, and no more.</summary>
    ExactlyOne,

    /// <summary>No more than one of the names is given.</summary>
    AtMostOne,

    /// <summary>All of the names are given, or none.</summary>
    Together,

    /// <summary>A type variable has to be of the .NET types in <see cref="ArgumentRule.Allowed"/>.</summary>
    WhereType
}

/// <summary>A rule between the arguments of a function, as <c>declare</c> writes it in the body.</summary>
public sealed record ArgumentRule
{
    internal ArgumentRule(RuleKind kind, IReadOnlyList<string> names) => (Kind, Names) = (kind, names);

    /// <summary>What it says.</summary>
    public RuleKind Kind { get; }

    /// <summary>The parameters it is about.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The values that <see cref="RuleKind.Limit"/> leaves.</summary>
    public IReadOnlyList<SExprBase> Allowed { get; init; } = [];

    /// <summary>The parameter that decides whether the rule applies, or null if it always does.</summary>
    public string? When { get; init; }

    /// <summary>The values of <see cref="When"/> at which the rule applies.</summary>
    public IReadOnlyList<SExprBase> Matches { get; init; } = [];

    // Whether the parameter that the rule compares with Matches, or with Allowed, takes an enum.
    internal bool MatchesEnum { get; init; }

    internal bool AllowsEnum { get; init; }

    /// <summary>Where it was written.</summary>
    public SourcePosition At { get; init; }

    /// <summary>The rule as it is written.</summary>
    public override string ToString()
    {
        var words = new List<string> { DeclaredRules.WordOf(Kind) };
        words.AddRange(Names);
        if (Kind == RuleKind.Limit) words.Add(Vector(Allowed));
        if (Kind == RuleKind.WhereType) words.Add(Allowed[0].ToSyntax());
        if (When is not null)
            words.AddRange([":when", When, Matches is [var only] ? only.ToSyntax() : Vector(Matches)]);
        return $"({string.Join(' ', words)})";

        static string Vector(IReadOnlyList<SExprBase> values) => $"[{string.Join(' ', values.Select(v => v.ToSyntax()))}]";
    }
}
