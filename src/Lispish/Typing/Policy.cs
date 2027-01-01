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

    /// <summary>A key read from a union of which some cases have none.</summary>
    SomeCasesLackKey,

    /// <summary>A match that leaves out a case which what is matched may be, going by its inferred type.</summary>
    CaseOfInferredType,

    /// <summary>A branch of a match on an indexed union that gives what the matched case does not say.</summary>
    ResultOfBranch,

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

    // The question that a verdict raises. One that raises none, such as a value that only may be nil, is reported in no mode.
    private static Question? RaisedBy(Verdict verdict) => verdict.IsRefusal ? Question.NeverFits : null;

    public bool Reports(Verdict verdict) => RaisedBy(verdict) is { } question && Asks(question);
}
