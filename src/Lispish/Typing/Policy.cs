namespace Lispish;

// What a check may have to say of a file's types.
internal enum Question
{
    /// <summary>A value that no value of the type taken can be, or only one holding nothing of what differs.</summary>
    NeverFits,

    /// <summary>
    /// A value or result of unknown type, or a union where one case is taken, where a type is to be met.
    /// </summary>
    UnknownValue,

    /// <summary>A Pid that does not say which server it runs, where one server is asked for.</summary>
    UnknownServer,

    /// <summary>A value that only may be nil, where nil is not taken.</summary>
    MayBeNil,

    /// <summary>What first, get and the like give, which is nil where there is nothing to give.</summary>
    NilFromLookup,

    /// <summary>A value of a declared (or ...) of which only some members are taken.</summary>
    OtherChoice,

    /// <summary>A key read from a union of which some cases have none.</summary>
    SomeCasesLackKey,

    /// <summary>A match that leaves out a case which what is matched may be, going by its inferred type.</summary>
    CaseOfInferredType,

    /// <summary>A branch of a match on an indexed union that gives what the matched case does not say.</summary>
    ResultOfBranch,

    /// <summary>A container passed where its type is declared, which may already keep another one.</summary>
    UnkeptContainer,

    /// <summary>A write into a declared .NET array, which .NET may take whatever it is declared to hold.</summary>
    ArrayWrite,

    /// <summary>A set! that gives a let or loop name another type than it started with.</summary>
    ChangedType
}

// Which questions are asked, which is what strict mode changes. Relations gives the same answers in every mode, and so
// does Inference except for (expect Any x): see Inference.TakesExpectedAny.
internal sealed class Policy
{
    private readonly bool _strict;

    private Policy(bool strict) => _strict = strict;

    public static readonly Policy Loose = new(false);

    public static readonly Policy Strict = new(true);

    public bool Asks(Question question) => question switch
    {
        Question.NeverFits => true,
        _ => _strict
    };

    // The question that a verdict raises. One that raises none, such as a number that may not be whole, is reported in no mode.
    private static Question? RaisedBy(Verdict verdict) =>
        verdict.IsRefusal ? Question.NeverFits
        : verdict.Why is { } why && IsNil(why) ? Question.MayBeNil
        : verdict.Why is { } other && IsOtherChoice(other) ? Question.OtherChoice
        // A Pid says nothing of which server it runs, so it is not known to be the one that is asked for.
        : verdict.Why is { Given: NamedType { Name: "Pid", Arguments.Count: 0 }, Wanted: NamedType { Name: "Pid", Arguments.Count: 1 } }
            ? Question.UnknownServer
        : null;

    private static bool IsOtherChoice(Reason why) => why.Given is UnionType
        ? why.Kind == ReasonKind.SomeChoicesDoNot
        : why.Because is { } below && IsOtherChoice(below);

    // The first union on the way down says what differs. A type that is merely unknown may be nil too, and lists no choices.
    private static bool IsNil(Reason why) => why.Given is UnionType union
        ? why.Kind == ReasonKind.MayBeNil && union.Choices.Contains(TypeExpr.Nil)
        : why.Because is { } below && IsNil(below);

    /// <param name="fromLookup">Whether the value judged is what a lookup gave.</param>
    /// <param name="declared">Whether the type judged is one that was written for the value.</param>
    public Question? Raised(Verdict verdict, bool fromLookup = false, bool declared = false)
    {
        var question = RaisedBy(verdict);
        if (question == Question.MayBeNil && fromLookup
            // A lookup does not account for nil among what the value holds.
            && verdict.Why!.Given is UnionType union && union.Choices.Contains(TypeExpr.Nil)) question = Question.NilFromLookup;
        // The or that a library's result is typed as says less than one that was written.
        if (question == Question.OtherChoice && !declared) return null;
        return question is { } asked && Asks(asked) ? asked : null;
    }
}
