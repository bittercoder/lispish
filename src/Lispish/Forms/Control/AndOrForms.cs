namespace Lispish;

/// <summary>
/// (and expr...) and (or expr...) stop at the first value that decides the answer, which is false for "and" and true for
/// "or", and give it. If none before the last does, the last expression is carried on with. While it waits, the state is
/// what is left, starting with the expression waited for.
/// </summary>
internal abstract class ShortCircuitForm(string name, bool stopWhen) : WaitingForm(name)
{
    public override Step Evaluate(EvalContext context, List form)
    {
        var rest = form.Rest;
        if (rest.IsEmpty) return Step.Value(Empty);

        for (; !rest.Rest.IsEmpty; rest = rest.Rest)
        {
            var value = context.Eval(rest.First);
            if (Evaluator.IsTruthy(value) == stopWhen) return Step.Value(value);
        }

        return context.Tail(rest.First);
    }

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress) =>
        form.Rest.IsEmpty ? Wait.Value(Empty) : From(form.Rest, env, ref progress);

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress) =>
        Evaluator.IsTruthy(value) == stopWhen
            ? Wait.Value(value)
            : From(((List)progress.State!).Rest, env, ref progress);

    private SExprBase Empty => stopWhen ? NilValue.Instance : BooleanValue.True;

    private static Wait From(List rest, Environment env, ref Progress progress)
    {
        if (rest.Rest.IsEmpty) return Wait.Tail(rest.First, env);
        progress.State = rest;
        return Wait.For(rest.First, env);
    }
}

internal sealed class AndForm() : ShortCircuitForm("and", stopWhen: false)
{
    protected override Evaluator.SpecialForm Describe() => new("(and expr...)", "Evaluates each expression in order, and gives the first value that is false, or else the last one.")
    {
        WrittenParts = ["expr"],
        Parts = [FormPart.Code("[expr...]")],
        Layout = FormLayout.Choice
    };


}

internal sealed class OrForm() : ShortCircuitForm("or", stopWhen: true)
{
    protected override Evaluator.SpecialForm Describe() => new("(or expr...)", "Evaluates each expression in order, and gives the first value that is true, or else the last one.")
    {
        WrittenParts = ["expr"],
        Parts = [FormPart.Code("[expr...]")],
        Layout = FormLayout.Choice
    };


}
