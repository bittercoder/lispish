namespace Lispish;

/// <summary>The form that puts evaluation off. It uses only what an <see cref="EvalContext"/> gives.</summary>
internal static class LazyForms
{
    // (lazy-seq body...) evaluates the body when the sequence is first read, not now.
    public static Step LazySeq(EvalContext context, List form)
    {
        return Step.Value(context.Defer(() =>
        {
            var result = context.Child().EvalBody(form.Rest);
            if (result is NilValue) return List.Empty;
            return Sequences.IsSequence(result)
                ? (ISequence)result
                : throw new EvalException(
                    $"lazy-seq: expected a list or sequence, got {result.ToSyntax()}", form.Position);
        }, form.Position));
    }
}
