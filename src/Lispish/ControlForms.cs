namespace Lispish;

/// <summary>The forms that choose what is evaluated. Each uses only what an <see cref="EvalContext"/> gives.</summary>
internal static class ControlForms
{
    // (if test then [else]) evaluates the test and carries on with the branch it takes. A missing else gives nil.
    public static Step If(EvalContext context, List form)
    {
        context.CheckIf(form);
        if (Evaluator.IsTruthy(context.Eval(form[1]))) return context.Tail(form[2]);
        return form.Count == 4 ? context.Tail(form[3]) : Step.Value(NilValue.Instance);
    }

    // (do expr...) evaluates each expression and gives the last.
    public static Step Do(EvalContext context, List form) => context.TailBody(form.Rest);

    public static Step And(EvalContext context, List form) => AndOr(context, form, stopWhen: false);

    public static Step Or(EvalContext context, List form) => AndOr(context, form, stopWhen: true);

    // (and expr...) and (or expr...) stop at the first value that decides the answer, which is false for "and" and
    // true for "or", and give it. If none before the last does, the last expression is carried on with.
    private static Step AndOr(EvalContext context, List form, bool stopWhen)
    {
        var rest = form.Rest;
        if (rest.IsEmpty) return Step.Value(stopWhen ? NilValue.Instance : BooleanValue.True);

        for (; !rest.Rest.IsEmpty; rest = rest.Rest)
        {
            var value = context.Eval(rest.First);
            if (Evaluator.IsTruthy(value) == stopWhen) return Step.Value(value);
        }

        return context.Tail(rest.First);
    }
}
