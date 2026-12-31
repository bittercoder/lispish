namespace Lispish;

// A call that makes a function other than pure, and the chain of calls from there to the built-in or unknown one.
internal sealed record Cause(Effect Effect, bool Repeats, IReadOnlyList<(string Caller, string Callee)> Chain, SourcePosition At)
{
    // What is called, as in "g, which calls println".
    public string Called => string.Join(", which calls ", Chain.Select(c => c.Callee));
}

// What some code does: the strongest of its causes.
internal sealed record Effects(
    IReadOnlyList<Cause> Causes,
    // The parameters that are called, whose effects the function has as well.
    IReadOnlyList<string> Of)
{
    // A known effect outranks unknown.
    public Effect Effect =>
        Has(Effect.Effects) ? Effect.Effects : Has(Effect.Unknown) ? Effect.Unknown : Has(Effect.Reads) ? Effect.Reads : Effect.Pure;

    // Whether it is pure whatever it is given.
    public bool IsPure => Causes.Count == 0 && Of.Count == 0;

    private bool Has(Effect effect) => Causes.Any(c => c.Effect == effect);
}
