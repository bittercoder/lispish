namespace Lispish;

public sealed partial class Evaluator
{
    private void DefineVectors()
    {
        // For the macros of the libraries that bind the names they are given.
        DefineBuiltin("%binding-list", args => args is [var written] ? BindingList.Of(written) ?? written
            : throw EvalException.Misused("%binding-list takes one argument"),
            signature: "x", doc: "The list that a vector of names stands for, and x itself if it is anything else.");
        DefineBuiltin("vector", args => VectorValue.Of(args),
            signature: "& items", doc: "Makes a vector of the items, which is read by index and never changes. It is the same as #(1 2 3).");
        DefineBuiltin("vector?", args => args.Count == 1
            ? Boolean(args[0] is VectorValue)
            : throw EvalException.Misused("vector? takes exactly one argument"),
            signature: "x", doc: "True if x is a vector.");
    }
}
