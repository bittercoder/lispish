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
            if (Evaluator.Condition(value, rest.First, form) == stopWhen) return Step.Value(value);
        }

        // A call is left in tail position, so what it gives is for whatever reads it to check.
        if (rest.First is List) return context.Tail(rest.First);
        var last = context.Eval(rest.First);
        Evaluator.Condition(last, rest.First, form);
        return Step.Value(last);
    }

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress) =>
        form.Rest.IsEmpty ? Wait.Value(Empty) : From(form.Rest, env, ref progress);

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        var rest = (List)progress.State!;
        return Evaluator.Condition(value, rest.First, form) == stopWhen || rest.Rest.IsEmpty
            ? Wait.Value(value)
            : From(rest.Rest, env, ref progress);
    }

    private SExprBase Empty => stopWhen ? BooleanValue.False : BooleanValue.True;

    private static Wait From(List rest, Environment env, ref Progress progress)
    {
        if (rest.Rest.IsEmpty && rest.First is List) return Wait.Tail(rest.First, env);
        progress.State = rest;
        return Wait.For(rest.First, env);
    }
}

internal sealed class AndForm() : ShortCircuitForm("and", stopWhen: false)
{
    protected override Evaluator.SpecialForm Describe() => new("(and expr...)", "Evaluates each expression in order, and gives false at the first one that is false, or else true. Each must be true or false.")
    {
        WrittenParts = ["expr"],
        Parts = [FormPart.Code("[expr...]")],
        Layout = FormLayout.Choice
    };
}

internal sealed class OrForm() : ShortCircuitForm("or", stopWhen: true)
{
    protected override Evaluator.SpecialForm Describe() => new("(or expr...)", "Evaluates each expression in order, and gives true at the first one that is true, or else false. Each must be true or false.")
    {
        WrittenParts = ["expr"],
        Parts = [FormPart.Code("[expr...]")],
        Layout = FormLayout.Choice
    };
}
