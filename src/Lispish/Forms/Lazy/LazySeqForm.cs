using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (lazy-seq body...) makes a sequence whose body is evaluated when it is first read, not now.
/// </summary>
internal sealed class LazySeqForm() : BuiltInForm("lazy-seq")
{
    protected override Evaluator.SpecialForm Describe() => new("(lazy-seq body...)", "Makes a sequence whose body is evaluated when it is first read, not now.")
    {
        CheckStatically = static (_, form) => Check(form),
        Parts = [P.Deferred("body...") with { IsBody = false }]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        Check(form);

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

    // Made by running the form, and by an editor, rather than by the descriptor's Check, which would cost a call more
    // each time the form is run.
    private static void Check(List form)
    {
        if (form.Count < 2) throw Evaluator.Misshapen("lazy-seq expects (lazy-seq body...)", form);
    }
}
