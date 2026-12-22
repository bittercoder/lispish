namespace Lispish;

public sealed partial class Evaluator
{
    // (form-loc form) is where a form was written, as "file:line", which the flow and pipeline macros record in their nodes.
    private void DefineFormLoc() => DefineBuiltin("form-loc", args =>
    {
        if (args.Count != 1) throw new EvalException("form-loc takes a form", default);
        var at = args[0].Position;
        if (!at.IsKnown) return NilValue.Instance;
        return new StringValue($"{at.SourceId ?? "<input>"}:{at.Line}");
    }, signature: "form", doc: "Gives where the form was written, as \"file:line\" (\"<input>\" for text in no file), or nil if it was not read from text. A macro uses it to say where its argument was.");
}
