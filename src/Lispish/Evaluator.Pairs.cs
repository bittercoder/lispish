using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// Two values that can be replaced. Unlike a list, a pair changes in place, so two pairs are the same only if they are
/// the very same pair, and a pair can hold itself.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record PairValue(SExprBase First, SExprBase Second) : SExprBase
{
    internal override string KindName => "Pair";

    internal override bool TryWriteJson(System.Text.Json.Utf8JsonWriter writer, System.Text.Json.JsonSerializerOptions options)
    {
        LispJson.WriteAll(writer, [First, Second], options);
        return true;
    }

    public SExprBase First { get; set; } = First;

    public SExprBase Second { get; set; } = Second;

    public bool Equals(PairValue? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);

    public override string ToSyntax() =>
        RuntimeHelpers.TryEnsureSufficientExecutionStack()
            ? $"#<pair {First.ToSyntax()} {Second.ToSyntax()}>"
            : "#<pair ...>";
}

public sealed partial class Evaluator
{
    private void DefinePairs()
    {
        DefineBuiltin("pair", args => args.Count == 2
            ? new PairValue(args[0], args[1])
            : throw EvalException.Misused("pair takes exactly two arguments"),
            signature: ["first", "second"], doc: "Makes a pair, which unlike a list can be changed in place.");
        DefineBuiltin("pair?", args => args.Count == 1
            ? Boolean(args[0] is PairValue)
            : throw EvalException.Misused("pair? takes exactly one argument"),
            signature: ["x"], doc: "True if x is a pair.");
        DefineBuiltin("pair-first", args => ThePair(args, 1, "pair-first").First, signature: ["p"],
            doc: "The first of a pair.");
        DefineBuiltin("pair-second", args => ThePair(args, 1, "pair-second").Second, signature: ["p"],
            doc: "The second of a pair.");
        DefineBuiltin("set-pair-first!", args => ThePair(args, 2, "set-pair-first!").First = args[1], signature: ["p", "value"],
            doc: "Replaces the first of a pair, and gives the new value.");
        DefineBuiltin("set-pair-second!", args => ThePair(args, 2, "set-pair-second!").Second = args[1], signature: ["p", "value"],
            doc: "Replaces the second of a pair, and gives the new value.");
    }

    private static PairValue ThePair(IReadOnlyList<SExprBase> args, int count, string name)
    {
        if (args.Count != count)
            throw EvalException.Misused($"{name} takes exactly {(count == 1 ? "one argument" : "two arguments")}");
        return args[0] as PairValue
            ?? throw new EvalException($"{name}: expected a pair, got {args[0].ToSyntax()}", args[0].Position);
    }
}
