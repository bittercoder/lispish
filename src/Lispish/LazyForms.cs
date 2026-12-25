namespace Lispish;

/// <summary>The form that puts evaluation off. It uses only what an <see cref="EvalContext"/> gives.</summary>
internal static class LazyForms
{
    // (lazy-seq body...) evaluates the body when the sequence is first read, not now.
    public static Step LazySeq(EvalContext context, List form)
    {
        if (form.Count < 2) throw context.Misshapen("lazy-seq expects (lazy-seq body...)", form);

        return Step.Value(context.Defer(() =>
        {
            var scope = context.Child();
            SExprBase result = NilValue.Instance;
            foreach (var expression in form.Rest) result = scope.Eval(expression);
            if (result is NilValue) return List.Empty;
            return Sequences.IsSequence(result)
                ? (ISequence)result
                : throw new EvalException(
                    $"lazy-seq: expected a list or sequence, got {result.ToSyntax()}", form.Position);
        }, form.Position));
    }
}
