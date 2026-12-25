using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>The form that puts evaluation off. It uses only what an <see cref="EvalContext"/> gives.</summary>
internal static class LazyForms
{
    public static Dictionary<string, Evaluator.SpecialForm> Forms => new()
    {
        ["lazy-seq"] = new("(lazy-seq body...)", "Makes a sequence whose body is evaluated when it is first read, not now.") { CheckStatically = static (form, _) => RequireBody(form), Evaluate = static (context, form) => LazySeq(context, form), Parts = [P.Deferred("body...") with { IsBody = false }] }
    };

    // Made by running the form, and by an editor, rather than by the descriptor's Check, which would cost a call more
    // each time the form is run.
    public static void RequireBody(List form)
    {
        if (form.Count < 2) throw Evaluator.Misshapen("lazy-seq expects (lazy-seq body...)", form);
    }

    // (lazy-seq body...) evaluates the body when the sequence is first read, not now.
    public static Step LazySeq(EvalContext context, List form)
    {
        RequireBody(form);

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
