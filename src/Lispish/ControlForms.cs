namespace Lispish;

/// <summary>The forms that choose what is evaluated. Each uses only what an <see cref="EvalContext"/> gives.</summary>
internal static class ControlForms
{
    // (if test then [else]) evaluates the test and carries on with the branch it takes. Its check is made first.
    public static Step If(EvalContext context, List form) =>
        context.Tail(Branch(form, context.Eval(form[1])));

    // The branch of an if that its test chooses, which the walk for code that awaits takes too. A missing else is nil.
    public static SExprBase Branch(List form, SExprBase test)
    {
        if (Evaluator.IsTruthy(test)) return form[2];
        return form.Count == 4 ? form[3] : NilValue.Instance;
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
