using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (if test then [else]) evaluates the test and carries on with the branch it takes. Its check is made first.
/// </summary>
internal sealed class IfForm() : WaitingForm("if")
{
    protected override Evaluator.SpecialForm Describe() => Evaluator.CheckedByParts(new("(if test then [else])", "Evaluates then if test is true, which is anything but false and nil, and otherwise else. With no else, gives nil when the test is not true.")
    {
        Example = "(if (> x 0) \"more\" \"none\")",
        Parts = [P.Value("test"), FormPart.Code("value for when it is true") with { Word = "then" }, FormPart.Code("[value for when it is not]") with { Word = "else" }],
        Layout = FormLayout.Choice
    });

    public override Step Evaluate(EvalContext context, List form) => context.Tail(Branch(form, context.Eval(form[1])));

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress) =>
        Wait.For(form[1], env);

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress) =>
        Wait.Tail(Branch(form, value), env);

    // The branch that the test chooses. A missing else is nil.
    private static SExprBase Branch(List form, SExprBase test)
    {
        if (Evaluator.IsTruthy(test)) return form[2];
        return form.Count == 4 ? form[3] : NilValue.Instance;
    }
}
