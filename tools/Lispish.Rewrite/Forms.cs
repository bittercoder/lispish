namespace Lispish.Rewrite;

internal enum Slot
{
    Code,
    Parameters,
    MacroParameters,
    Fields,

    Bindings,

    Member,

    Method,

    UnionPart,

    ServerClause,
    Endpoint,
    SelectClause,

    // Patterns and results in turn, each pattern with an optional :when guard.
    MatchClauses,

    // Values that are not evaluated and results in turn.
    CaseClauses,

    Shape,
}

// Slot is at the argument At, and at every one after it if Repeats. An At below zero counts from the end.
internal sealed record FormRule(Slot Slot, int At, bool Repeats = false, string? NewName = null);

internal static class Forms
{
    // Where each form binds names. define, define-async and => are rewritten on their own; forms that are not here are
    // code all through.
    public static readonly IReadOnlyDictionary<string, FormRule> Table = new Dictionary<string, FormRule>
    {
        ["lambda"] = new(Slot.Parameters, 1, NewName: "fn"),
        ["async-lambda"] = new(Slot.Parameters, 1, NewName: "fn-async"),
        ["fn"] = new(Slot.Parameters, 1),
        ["fn-async"] = new(Slot.Parameters, 1),
        ["defmacro"] = new(Slot.MacroParameters, 2),
        ["defpattern"] = new(Slot.Parameters, 2),
        ["defgeneric"] = new(Slot.Parameters, 2),
        ["defmethod"] = new(Slot.Parameters, 2),

        ["let"] = new(Slot.Bindings, 1),
        ["when-let"] = new(Slot.Bindings, 1),
        ["if-let"] = new(Slot.Bindings, 1),
        ["doseq"] = new(Slot.Bindings, 1),
        ["doseq-chan"] = new(Slot.Bindings, 1),
        ["dotimes"] = new(Slot.Bindings, 1),
        ["using"] = new(Slot.Bindings, 1),
        // Forms of the tests' own extensions.
        ["for-range"] = new(Slot.Bindings, 1),
        ["with-all"] = new(Slot.Bindings, 1),

        ["defrecord"] = new(Slot.Fields, 2),
        ["defexception"] = new(Slot.Fields, -1),
        ["defclass"] = new(Slot.Member, 2, Repeats: true),
        ["definterface"] = new(Slot.Member, 2, Repeats: true),
        ["reify"] = new(Slot.Member, 1, Repeats: true),
        ["defunion"] = new(Slot.UnionPart, 2, Repeats: true),
        ["defunion-types"] = new(Slot.UnionPart, 2, Repeats: true),
        ["defprotocol"] = new(Slot.Method, 2, Repeats: true),
        ["extend"] = new(Slot.Method, 3, Repeats: true),
        ["defserver"] = new(Slot.ServerClause, 2, Repeats: true),
        ["defendpoints"] = new(Slot.Endpoint, 2, Repeats: true),
        ["select"] = new(Slot.SelectClause, 1, Repeats: true),
        ["match"] = new(Slot.MatchClauses, 2),
        ["receive"] = new(Slot.MatchClauses, 1),
        ["case"] = new(Slot.CaseClauses, 2),
        ["declare"] = new(Slot.Shape, 1, Repeats: true),
    };
}
