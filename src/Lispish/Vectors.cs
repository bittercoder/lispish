namespace Lispish;

public sealed partial class Evaluator
{
    private void DefineVectors()
    {
        DefineBuiltin("vector", args => VectorValue.Of(args),
            signature: "& items", doc: "Makes a vector of the items, which is read by index and never changes. It is the same as #(1 2 3).");
        DefineBuiltin("vector?", args => args.Count == 1
            ? Boolean(args[0] is VectorValue)
            : throw EvalException.Misused("vector? takes exactly one argument"),
            signature: "x", doc: "True if x is a vector.");
    }
}
