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
}
